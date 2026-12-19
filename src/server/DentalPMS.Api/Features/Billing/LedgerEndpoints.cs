using System.Data;
using System.Globalization;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Billing;

internal static class LedgerEndpoints
{
    public static void MapLedgerEndpoints(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("").RequireAuthorization("RecordPayments").WithTags("Billing");
        group.MapGet("/patients/{id:guid}/ledger", ReadAsync);
        group.MapPost("/patients/{id:guid}/payments",
            (Guid id, RecordPayment request, HttpContext context, LedgerPosting service, CancellationToken token) =>
                service.PayAsync(id, request, context, token));
        group.MapPost("/patients/{id:guid}/adjustments",
            (Guid id, RecordAdjustment request, HttpContext context, LedgerPosting service, CancellationToken token) =>
                service.AdjustAsync(id, request, context, token));
        group.MapPost("/ledger/{id:guid}/reverse",
            (Guid id, ReversePayment request, HttpContext context, LedgerPosting service, CancellationToken token) =>
                service.ReverseAsync(id, request, context, token));
    }

    private static async Task<IResult> ReadAsync(Guid id, PmsDbContext database, TimeProvider clock, CancellationToken token,
        int page = 1)
    {
        if (page is < 1 or > 10000)
        {
            return Results.BadRequest();
        }

        await using var snapshot = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        if (!await database.Patients.AnyAsync(item => item.Id == id, token))
        {
            return Results.NotFound();
        }

        const int pageSize = 25;
        var transactions = database.LedgerTransactions.AsNoTracking().Where(item => item.PatientId == id);
        var all = await transactions.Select(item => new AccountEntry(item.Id, item.Type, item.Amount, database.ChargeSettlements.Where(settled => settled.ChargeId == item.Id).Select(settled => (decimal?)settled.Amount).FirstOrDefault() ?? item.InsuranceEstimate,
            item.PaymentMethod, item.ReferenceTransactionId, item.TransactionAt)).ToListAsync(token);
        var (today, zone) = await AccountEndpoints.TodayAsync(database, clock, token);
        var account = AccountMath.Summarize(all, today, zone);
        var rows = await transactions.OrderByDescending(item => item.TransactionAt).ThenByDescending(item => item.RecordedAt)
            .ThenBy(item => item.Id).Skip((page - 1) * pageSize).Take(pageSize + 1)
            .Select(item => new
            {
                Entry = item,
                Name = item.RecordedBy.Name,
                CanReverse = item.Type == LedgerKind.Payment && !database.LedgerTransactions.Any(reversal =>
                    reversal.ReferenceTransactionId == item.Id && reversal.Type == LedgerKind.PaymentReversal)
            }).ToListAsync(token);
        await snapshot.CommitAsync(token);

        return Results.Ok(new
        {
            balance = Money(account.Balance),
            account = AccountEndpoints.Aging(account),
            entries = rows.Take(pageSize).Select(item => Response(item.Entry, item.Name, item.CanReverse)),
            hasMore = rows.Count > pageSize
        });
    }

    internal static LedgerEntryResponse Response(LedgerTransaction item, string actor, bool canReverse)
    {
        var amount = item.Type is LedgerKind.Payment or LedgerKind.CreditAdjustment ? -item.Amount : item.Amount;
        return new LedgerEntryResponse(item.Id, item.Type, Money(item.Amount), Money(amount), item.Description,
            item.TransactionAt, item.RecordedAt, actor, item.PaymentMethod, item.ReferenceTransactionId, canReverse);
    }

    private static string Money(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);
}
