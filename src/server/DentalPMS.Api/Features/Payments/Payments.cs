using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using DentalPMS.Api.Features.Auth;
using DentalPMS.Api.Features.Billing;
using DentalPMS.Api.Features.Intake;
using DentalPMS.Api.Features.Messaging;
using DentalPMS.Api.Features.Patients;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Payments;

/// <summary>A card payment, taken at the desk or asked for by a link. Only the brand and last four digits are kept.</summary>
public sealed class CardPayment
{
    public Guid Id { get; init; }
    public Guid PatientId { get; init; }
    public decimal Amount { get; init; }
    /// <summary>Desk, Text to pay or Visit page.</summary>
    public required string Source { get; init; }
    /// <summary>Requested, Paid, Declined or Cancelled.</summary>
    public string Status { get; set; } = "Requested";
    public string? TokenHash { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public Guid CreatedById { get; init; }
    public DateTimeOffset? ExpiresAt { get; init; }
    public DateTimeOffset? PaidAt { get; set; }
    public string? CardBrand { get; set; }
    public string? CardLast4 { get; set; }
    public string? ProcessorReference { get; set; }
    public string? FailureReason { get; set; }
    public Guid? LedgerTransactionId { get; set; }
}

internal static class PaymentMapping
{
    public static void MapPayments(this ModelBuilder builder)
    {
        builder.Entity<CardPayment>(entity =>
        {
            entity.ToTable("card_payment");
            entity.Property(item => item.Id).HasColumnName("id");
            entity.Property(item => item.PatientId).HasColumnName("patient_id");
            entity.Property(item => item.Amount).HasColumnName("amount").HasPrecision(12, 2);
            entity.Property(item => item.Source).HasColumnName("source").HasMaxLength(20);
            entity.Property(item => item.Status).HasColumnName("status").HasMaxLength(12);
            entity.Property(item => item.TokenHash).HasColumnName("token_hash").HasMaxLength(64);
            entity.Property(item => item.CreatedAt).HasColumnName("created_at");
            entity.Property(item => item.CreatedById).HasColumnName("created_by_id");
            entity.Property(item => item.ExpiresAt).HasColumnName("expires_at");
            entity.Property(item => item.PaidAt).HasColumnName("paid_at");
            entity.Property(item => item.CardBrand).HasColumnName("card_brand").HasMaxLength(20);
            entity.Property(item => item.CardLast4).HasColumnName("card_last4").HasMaxLength(4);
            entity.Property(item => item.ProcessorReference).HasColumnName("processor_reference").HasMaxLength(40);
            entity.Property(item => item.FailureReason).HasColumnName("failure_reason").HasMaxLength(120);
            entity.Property(item => item.LedgerTransactionId).HasColumnName("ledger_transaction_id");
            entity.HasIndex(item => item.TokenHash).IsUnique().HasFilter("token_hash IS NOT NULL");
            entity.HasIndex(item => new { item.PatientId, item.CreatedAt });
            entity.HasOne<Patient>().WithMany().HasForeignKey(item => item.PatientId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}

public sealed record CardDetails(string Number, string Expiry, string Cvc, string? Name = null);

/// <summary>What takes the money. Only a simulated one exists: no card is charged and no number is sent anywhere.</summary>
public interface ICardProcessor
{
    string Name { get; }
    (bool Approved, string Reference, string? Reason) Charge(decimal amount, string number);
}

/// <summary>
/// Approves everything except the usual processor test numbers for failures: 4000 0000 0000 0002 is declined and
/// 4000 0000 0000 9995 has insufficient funds.
/// </summary>
internal sealed class SimulatedCardProcessor : ICardProcessor
{
    public string Name => "Simulated card processor (no card is charged)";

    public (bool Approved, string Reference, string? Reason) Charge(decimal amount, string number) => number switch
    {
        "4000000000000002" => (false, "", "The card was declined."),
        "4000000000009995" => (false, "", "Insufficient funds."),
        _ => (true, $"sim_{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8))}", null)
    };
}

internal sealed class PaymentService(PmsDbContext database, ICardProcessor processor, TimeProvider clock)
{
    /// <summary>Checks the card is well formed and not expired. The number itself is never stored or logged.</summary>
    public static string? Invalid(CardDetails? card, DateTimeOffset now, out string digits)
    {
        digits = "";
        if (card is null) return "Enter the card details.";
        digits = new string((card.Number ?? "").Where(char.IsAsciiDigit).ToArray());
        if (digits.Length is < 13 or > 19 || !Luhn(digits)) return "Check the card number.";
        var parts = (card.Expiry ?? "").Split('/', StringSplitOptions.TrimEntries);
        if (parts.Length != 2 || !int.TryParse(parts[0], out var month) || !int.TryParse(parts[1], out var year) ||
            month is < 1 or > 12) return "Enter the expiry as MM/YY.";
        if (year < 100) year += 2000;
        if (year is < 2000 or > 2100) return "Enter the expiry as MM/YY.";
        if (new DateOnly(year, month, 1).AddMonths(1) <= DateOnly.FromDateTime(now.UtcDateTime)) return "This card has expired.";
        if ((card.Cvc ?? "").Length is < 3 or > 4 || !card.Cvc!.All(char.IsAsciiDigit)) return "Check the security code.";
        return null;
    }

    private static bool Luhn(string digits)
    {
        var sum = 0;
        for (var index = 0; index < digits.Length; index++)
        {
            var digit = digits[digits.Length - 1 - index] - '0';
            if (index % 2 == 1) digit = digit * 2 > 9 ? digit * 2 - 9 : digit * 2;
            sum += digit;
        }

        return sum % 10 == 0;
    }

    private static string Brand(string digits) => digits[0] switch
    {
        '4' => "Visa",
        '5' or '2' => "Mastercard",
        '3' => "Amex",
        '6' => "Discover",
        _ => "Card"
    };

    /// <summary>Charges the card and, when approved, posts the payment to the ledger in the same save.</summary>
    public async Task<CardPayment> ChargeAsync(CardPayment payment, string digits, Guid requestId, CancellationToken token)
    {
        var (approved, reference, reason) = processor.Charge(payment.Amount, digits);
        payment.CardBrand = Brand(digits);
        payment.CardLast4 = digits[^4..];
        if (!approved)
        {
            payment.Status = "Declined";
            payment.FailureReason = reason;
            await database.SaveChangesAsync(token);
            return payment;
        }

        var now = clock.GetUtcNow();
        var ledger = new LedgerTransaction
        {
            Id = Guid.NewGuid(),
            PatientId = payment.PatientId,
            Type = LedgerKind.Payment,
            Amount = payment.Amount,
            PaymentMethod = PaymentMethod.Card,
            Description = $"{payment.CardBrand} •••• {payment.CardLast4} ({payment.Source.ToLowerInvariant()})",
            TransactionAt = now,
            RecordedAt = now,
            RecordedById = payment.CreatedById,
            RequestId = requestId,
            RequestFingerprint = RequestIdentity.Fingerprint(new { payment.Id, payment.Amount })
        };
        database.LedgerTransactions.Add(ledger);
        payment.Status = "Paid";
        payment.PaidAt = now;
        payment.ProcessorReference = reference;
        payment.LedgerTransactionId = ledger.Id;
        await database.SaveChangesAsync(token);
        return payment;
    }

    /// <summary>The approved payment an earlier request with this ID already made, if any.</summary>
    public async Task<CardPayment?> EarlierAsync(Guid requestId, CancellationToken token)
    {
        var ledgerId = await database.LedgerTransactions.AsNoTracking().Where(item => item.RequestId == requestId)
            .Select(item => (Guid?)item.Id).FirstOrDefaultAsync(token);
        return ledgerId is null ? null
            : await database.CardPayments.AsNoTracking().SingleOrDefaultAsync(item => item.LedgerTransactionId == ledgerId, token);
    }

    /// <summary>
    /// Charges a new payment unless a request with the same ID already succeeded. The request ID is locked first, so
    /// two identical requests at the same moment can't both reach the processor.
    /// </summary>
    public async Task<CardPayment> ChargeOnceAsync(CardPayment payment, string digits, Guid requestId, CancellationToken token)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(token);
        await RequestIdentity.LockAsync(database, "card", requestId, token);
        if (await EarlierAsync(requestId, token) is { } earlier) return earlier;
        database.CardPayments.Add(payment);
        await ChargeAsync(payment, digits, requestId, token);
        await transaction.CommitAsync(token);
        return payment;
    }

    public async Task<decimal> OwesAsync(Guid patientId, CancellationToken token)
    {
        var (today, zone) = await AccountEndpoints.TodayAsync(database, clock, token);
        var entries = await database.LedgerTransactions.AsNoTracking().Where(item => item.PatientId == patientId)
            .Select(item => new AccountEntry(item.Id, item.Type, item.Amount,
                database.ChargeSettlements.Where(settled => settled.ChargeId == item.Id).Select(settled => (decimal?)settled.Amount)
                    .FirstOrDefault() ?? item.InsuranceEstimate, item.PaymentMethod, item.ReferenceTransactionId, item.TransactionAt))
            .ToListAsync(token);
        return Math.Max(0, AccountMath.Summarize(entries, today, zone).PatientPortion);
    }
}

public sealed record VisitPayRequest(Guid RequestId, CardDetails? Card);
public sealed record DeskCardRequest(Guid RequestId, string Amount, CardDetails Card);
public sealed record PayLinkRequest(string Amount, bool Text = true);
public sealed record PayPageResponse(string Practice, string FirstName, string Amount, string Status, string? Paid, string Processor);
public sealed record PaymentResult(Guid Id, string Status, string Amount, string? Card, string? Reason);

internal static class PaymentEndpoints
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public static void MapPaymentEndpoints(this RouteGroupBuilder api)
    {
        var staff = api.MapGroup("").RequireAuthorization(Permissions.RecordPayments).WithTags("Card payments");
        staff.MapPost("/patients/{id:guid}/card-payments", DeskAsync);
        staff.MapPost("/patients/{id:guid}/payment-links", LinkAsync);
        staff.MapGet("/patients/{id:guid}/card-payments", ListAsync);

        var pay = api.MapGroup("/pay/{token}").AllowAnonymous().RequireRateLimiting("visit-page").WithTags("Card payments");
        pay.MapGet("", ReadLinkAsync);
        pay.MapPost("", PayLinkAsync);
        api.MapPost("/visit/{token}/pay", PayFromVisitAsync).AllowAnonymous().RequireRateLimiting("visit-page").WithTags("Visit page");
    }

    private static bool Amount(string? text, out decimal amount) =>
        decimal.TryParse(text, NumberStyles.Number, Invariant, out amount) && amount is > 0 and <= 50_000 &&
        decimal.Round(amount, 2) == amount;

    private static PaymentResult Result(CardPayment payment) => new(payment.Id, payment.Status, payment.Amount.ToString("0.00", Invariant),
        payment.CardLast4 is null ? null : $"{payment.CardBrand} •••• {payment.CardLast4}", payment.FailureReason);

    private static async Task<IResult> DeskAsync(Guid id, DeskCardRequest request, HttpContext context, PmsDbContext database,
        PaymentService payments, TimeProvider clock, CancellationToken token)
    {
        if (request.RequestId == Guid.Empty || !Amount(request.Amount, out var amount))
            return ApiProblem.Invalid(context, "Enter a positive USD amount.");
        if (PaymentService.Invalid(request.Card, clock.GetUtcNow(), out var digits) is { } problem) return ApiProblem.Invalid(context, problem);
        if (!await database.Patients.AnyAsync(item => item.Id == id, token)) return Results.NotFound();
        var payment = new CardPayment
        {
            Id = Guid.NewGuid(),
            PatientId = id,
            Amount = amount,
            Source = "Desk",
            CreatedAt = clock.GetUtcNow(),
            CreatedById = ApiProblem.ActorId(context)
        };
        return Results.Ok(Result(await payments.ChargeOnceAsync(payment, digits, request.RequestId, token)));
    }

    private static async Task<IResult> LinkAsync(Guid id, PayLinkRequest request, HttpContext context, PmsDbContext database,
        MessagingService messaging, TimeProvider clock, CancellationToken token)
    {
        if (!Amount(request.Amount, out var amount)) return ApiProblem.Invalid(context, "Enter a positive USD amount.");
        var patient = await database.Patients.AsNoTracking().SingleOrDefaultAsync(item => item.Id == id, token);
        if (patient is null) return Results.NotFound();
        var now = clock.GetUtcNow();
        var secret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(24)).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        var payment = new CardPayment
        {
            Id = Guid.NewGuid(),
            PatientId = id,
            Amount = amount,
            Source = "Text to pay",
            TokenHash = VisitPageEndpoints.Hash(secret),
            CreatedAt = now,
            CreatedById = ApiProblem.ActorId(context),
            ExpiresAt = now.AddDays(14)
        };
        database.CardPayments.Add(payment);
        var path = $"/pay/{secret}";
        string? text = null;
        if (request.Text)
        {
            var practice = await database.Practice.AsNoTracking().Select(item => item.Name).SingleAsync(token);
            var (message, error) = await messaging.SendAsync(patient, MessageChannel.Text, "PayLink",
                $"Hi {patient.FirstName}, {practice} here. You can pay your ${amount.ToString("0.00", Invariant)} balance securely: {context.Request.Scheme}://{context.Request.Host}{path}",
                null, payment.CreatedById, token);
            text = message is null ? error : "Sent";
        }

        await database.SaveChangesAsync(token);
        return Results.Ok(new { path, text, expiresAt = payment.ExpiresAt });
    }

    private static async Task<IResult> ListAsync(Guid id, PmsDbContext database, CancellationToken token) =>
        Results.Ok((await database.CardPayments.AsNoTracking().Where(item => item.PatientId == id)
            .OrderByDescending(item => item.CreatedAt).Take(50).ToListAsync(token)).Select(Result).ToList());

    private static async Task<CardPayment?> FindLinkAsync(string token, PmsDbContext database, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (token.Length is < 20 or > 64) return null;
        var hash = VisitPageEndpoints.Hash(token);
        var payment = await database.CardPayments.SingleOrDefaultAsync(item => item.TokenHash == hash, cancellationToken);
        return payment is null || payment.ExpiresAt < now || payment.Status == "Cancelled" ? null : payment;
    }

    private static IResult Gone(HttpContext context) =>
        ApiProblem.Result(context, 404, "This payment link has expired. Please call the office.", "LINK_EXPIRED");

    private static async Task<IResult> ReadLinkAsync(string token, HttpContext context, PmsDbContext database, ICardProcessor processor,
        TimeProvider clock, CancellationToken cancellationToken)
    {
        var payment = await FindLinkAsync(token, database, clock.GetUtcNow(), cancellationToken);
        if (payment is null) return Gone(context);
        context.Response.Headers.CacheControl = "no-store";
        context.Response.Headers["Referrer-Policy"] = "no-referrer";
        var first = await database.Patients.Where(item => item.Id == payment.PatientId).Select(item => item.FirstName).SingleAsync(cancellationToken);
        var practice = await database.Practice.AsNoTracking().Select(item => item.Name).SingleAsync(cancellationToken);
        return Results.Ok(new PayPageResponse(practice, first, payment.Amount.ToString("0.00", Invariant),
            payment.Status == "Paid" ? "Paid" : "Due", payment.PaidAt?.ToString("O"), processor.Name));
    }

    private static async Task<IResult> PayLinkAsync(string token, CardDetails card, HttpContext context, PmsDbContext database,
        PaymentService payments, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (PaymentService.Invalid(card, clock.GetUtcNow(), out var digits) is { } problem) return ApiProblem.Invalid(context, problem);
        // One payment per link: the link is locked while it is charged, and read again once the lock is held.
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var found = await FindLinkAsync(token, database, clock.GetUtcNow(), cancellationToken);
        if (found is null) return Gone(context);
        await RequestIdentity.LockAsync(database, "pay-link", found.Id, cancellationToken);
        await database.Entry(found).ReloadAsync(cancellationToken);
        if (found.Status != "Paid")
        {
            found.Status = "Requested";
            found.FailureReason = null;
            await payments.ChargeAsync(found, digits, Guid.NewGuid(), cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return Results.Ok(Result(found));
    }

    /// <summary>Pays what the patient owes from the visit page. The amount is worked out here, never sent by the phone.</summary>
    private static async Task<IResult> PayFromVisitAsync(string token, VisitPayRequest request, HttpContext context, PmsDbContext database,
        PaymentService payments, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (request.RequestId == Guid.Empty || request.Card is null) return ApiProblem.Invalid(context, "A request ID is required.");
        var card = request.Card;
        var now = clock.GetUtcNow();
        if (token.Length is < 20 or > 64) return Gone(context);
        var hash = VisitPageEndpoints.Hash(token);
        var link = await database.VisitLinks.AsNoTracking().SingleOrDefaultAsync(item => item.TokenHash == hash, cancellationToken);
        if (link is null || link.RevokedAt is not null || link.ExpiresAt < now) return Gone(context);
        if (PaymentService.Invalid(card, now, out var digits) is { } problem) return ApiProblem.Invalid(context, problem);
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await RequestIdentity.LockAsync(database, "card", request.RequestId, cancellationToken);
        if (await payments.EarlierAsync(request.RequestId, cancellationToken) is { } earlier) return Results.Ok(Result(earlier));
        var owes = await payments.OwesAsync(link.PatientId, cancellationToken);
        if (owes <= 0) return ApiProblem.Result(context, 409, "There is nothing to pay.", "NOTHING_OWED");
        var payment = new CardPayment
        {
            Id = Guid.NewGuid(),
            PatientId = link.PatientId,
            Amount = owes,
            Source = "Visit page",
            CreatedAt = now,
            CreatedById = link.CreatedById
        };
        database.CardPayments.Add(payment);
        await payments.ChargeAsync(payment, digits, request.RequestId, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Results.Ok(Result(payment));
    }
}
