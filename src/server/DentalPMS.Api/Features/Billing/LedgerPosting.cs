using System.Globalization;
using DentalPMS.Api.Features.Auth;
using DentalPMS.Api.Features.Patients;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Billing;

internal sealed class LedgerPosting(PmsDbContext database, ResourceRegistry resources, TimeProvider clock)
{
    public Task<IResult> PayAsync(Guid id, RecordPayment request, HttpContext context, CancellationToken token)
    {
        if (!TryAmount(request.Amount, out var amount) || request.Method is not PaymentMethod method || !Enum.IsDefined(method))
        {
            return Task.FromResult(ApiProblem.Invalid(context, "Enter a positive USD amount and a payment method."));
        }

        return PostAsync(new Movement(id, request.RequestId, LedgerKind.Payment, amount, method, request.Date,
            "Payment recorded", null), context, token);
    }

    public Task<IResult> AdjustAsync(Guid id, RecordAdjustment request, HttpContext context, CancellationToken token)
    {
        if (!TryAmount(request.Amount, out var amount) ||
            request.Type is not (LedgerKind.DebitAdjustment or LedgerKind.CreditAdjustment) ||
            !FieldValues.Required(request.Reason, 240))
        {
            return Task.FromResult(ApiProblem.Invalid(context, "Enter a positive adjustment amount, direction, and reason."));
        }

        return PostAsync(new Movement(id, request.RequestId, request.Type.Value, amount, null, null,
            request.Reason.Trim(), null), context, token);
    }

    public async Task<IResult> ReverseAsync(Guid id, ReversePayment request, HttpContext context, CancellationToken token)
    {
        if (!FieldValues.Required(request.Reason, 240))
        {
            return ApiProblem.Invalid(context, "Enter a reason for reversing the payment.");
        }

        var original = await database.LedgerTransactions.AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == id, token);
        if (original is null)
        {
            return Results.NotFound();
        }

        if (original.Type != LedgerKind.Payment)
        {
            return ApiProblem.Result(context, 409, "Only a recorded payment can be reversed.", "INVALID_LEDGER_OPERATION");
        }

        return await PostAsync(new Movement(original.PatientId, request.RequestId, LedgerKind.PaymentReversal,
            original.Amount, null, null, request.Reason.Trim(), original.Id), context, token);
    }

    private async Task<IResult> PostAsync(Movement movement, HttpContext context, CancellationToken token)
    {
        if (movement.RequestId == Guid.Empty)
        {
            return ApiProblem.Invalid(context, "A request ID is required.");
        }

        var actor = ApiProblem.ActorId(context);
        var fingerprint = RequestIdentity.Fingerprint(movement);
        await using var transaction = await database.Database.BeginTransactionAsync(token);
        await RequestIdentity.LockAsync(database, "ledger", movement.RequestId, token);
        if (await PatientEndpoints.LockPatientAsync(movement.PatientId, database, resources, token) is null)
        {
            return Results.NotFound();
        }

        var existing = await database.LedgerTransactions.AsNoTracking().Include(item => item.RecordedBy)
            .SingleOrDefaultAsync(item => item.RequestId == movement.RequestId, token);
        if (existing is not null)
        {
            if (existing.RecordedById != actor || existing.RequestFingerprint != fingerprint)
            {
                return RequestIdentity.Mismatch(context);
            }

            var canReverse = existing.Type == LedgerKind.Payment && !await AlreadyReversedAsync(existing.Id, token);
            return Results.Ok(LedgerEndpoints.Response(existing, existing.RecordedBy.Name, canReverse));
        }

        if (movement.Reference is Guid original && await AlreadyReversedAsync(original, token))
        {
            return ApiProblem.Result(context, 409, "This payment has already been reversed.", "PAYMENT_ALREADY_REVERSED");
        }

        var now = clock.GetUtcNow();
        var bookedAt = await TransactionTimeAsync(movement.Date, now, token);
        if (bookedAt is null)
        {
            return ApiProblem.Invalid(context, "Enter a payment date through today in the practice timezone.");
        }

        var row = new LedgerTransaction
        {
            Id = Guid.NewGuid(),
            PatientId = movement.PatientId,
            Type = movement.Type,
            Amount = movement.Amount,
            PaymentMethod = movement.Method,
            Description = movement.Description,
            TransactionAt = bookedAt.Value,
            RecordedAt = now,
            RecordedById = actor,
            ReferenceTransactionId = movement.Reference,
            RequestId = movement.RequestId,
            RequestFingerprint = fingerprint
        };
        database.LedgerTransactions.Add(row);
        await database.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        var actorName = context.Features.Get<StaffMember>()?.Name ?? "";
        return Results.Ok(LedgerEndpoints.Response(row, actorName, row.Type == LedgerKind.Payment));
    }

    private Task<bool> AlreadyReversedAsync(Guid id, CancellationToken token) =>
        database.LedgerTransactions.AnyAsync(item => item.Type == LedgerKind.PaymentReversal && item.ReferenceTransactionId == id, token);

    private async Task<DateTimeOffset?> TransactionTimeAsync(DateOnly? date, DateTimeOffset now, CancellationToken token)
    {
        if (date is null)
        {
            return now;
        }

        var zoneName = await database.Practice.Select(item => item.Timezone).SingleAsync(token);
        var zone = TimeZoneInfo.FindSystemTimeZoneById(zoneName);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        if (date.Value == today)
        {
            return now;
        }

        var local = date.Value.ToDateTime(new TimeOnly(12, 0));
        return date.Value > today || date.Value == DateOnly.MinValue || zone.IsInvalidTime(local)
            ? null : new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local, zone));
    }

    private static bool TryAmount(string? input, out decimal amount)
    {
        if (!decimal.TryParse(input, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out amount) ||
            amount <= 0 || amount > 9_999_999_999.99m || decimal.Round(amount, 2) != amount)
        {
            return false;
        }

        amount = decimal.Parse(amount.ToString("0.00", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        return true;
    }

    private sealed record Movement(Guid PatientId, Guid RequestId, LedgerKind Type, decimal Amount, PaymentMethod? Method,
        DateOnly? Date, string Description, Guid? Reference);
}
