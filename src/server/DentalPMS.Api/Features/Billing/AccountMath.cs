namespace DentalPMS.Api.Features.Billing;

public sealed record AccountEntry(
    Guid Id, LedgerKind Type, decimal Amount, decimal InsuranceEstimate, PaymentMethod? Method, Guid? Reference,
    DateTimeOffset At);

/// <summary>
/// One account's balance split into what insurance is still expected to pay and what the patient owes, with the
/// patient's share aged by how long each charge has been open.
/// </summary>
public sealed record AccountSummary(
    decimal Balance, decimal InsurancePending, decimal PatientPortion, decimal Current, decimal Days31To60,
    decimal Days61To90, decimal Over90)
{
    public static readonly AccountSummary Empty = new(0, 0, 0, 0, 0, 0, 0);

    public AccountSummary Plus(AccountSummary other) => new(
        Balance + other.Balance, InsurancePending + other.InsurancePending, PatientPortion + other.PatientPortion,
        Current + other.Current, Days31To60 + other.Days31To60, Days61To90 + other.Days61To90, Over90 + other.Over90);
}

/// <summary>Plain arithmetic over ledger rows. Nothing here is stored; it is worked out each time from the ledger.</summary>
public static class AccountMath
{
    public static decimal Impact(LedgerKind type, decimal amount) =>
        type is LedgerKind.Payment or LedgerKind.CreditAdjustment ? -amount : amount;

    public static AccountSummary Summarize(IReadOnlyCollection<AccountEntry> entries, DateOnly today, TimeZoneInfo zone)
    {
        var byId = entries.ToDictionary(item => item.Id);
        bool InsurancePayment(AccountEntry item) => item.Type == LedgerKind.Payment && item.Method == PaymentMethod.Insurance;
        bool InsuranceReversal(AccountEntry item) => item.Type == LedgerKind.PaymentReversal && item.Reference is Guid original &&
            byId.TryGetValue(original, out var paid) && InsurancePayment(paid);

        var balance = entries.Sum(item => Impact(item.Type, item.Amount));
        var expected = entries.Where(item => item.Type == LedgerKind.ProcedureCharge).Sum(item => item.InsuranceEstimate);
        var insurancePaid = entries.Where(InsurancePayment).Sum(item => item.Amount) -
            entries.Where(InsuranceReversal).Sum(item => item.Amount);
        var pending = Math.Max(0, expected - insurancePaid);
        var patient = balance - pending;

        // The patient's own charges, oldest first: each charge less what insurance is expected to pay, debit
        // adjustments, and reversed patient payments (the money came back, so it is owed again).
        var debits = entries
            .Select(item => item.Type switch
            {
                LedgerKind.ProcedureCharge => (item.At, Amount: item.Amount - item.InsuranceEstimate),
                LedgerKind.DebitAdjustment => (item.At, item.Amount),
                LedgerKind.PaymentReversal when !InsuranceReversal(item) => (item.At, item.Amount),
                _ => (item.At, Amount: 0m)
            })
            .Where(item => item.Amount > 0).OrderBy(item => item.At).ToList();
        var credits = entries.Where(item => (item.Type == LedgerKind.Payment && !InsurancePayment(item)) ||
            item.Type == LedgerKind.CreditAdjustment).Sum(item => item.Amount) + Math.Max(0, insurancePaid - expected);

        decimal current = 0, month = 0, two = 0, older = 0;
        foreach (var (at, amount) in debits)
        {
            var applied = Math.Min(credits, amount);
            credits -= applied;
            var open = amount - applied;
            if (open <= 0) continue;
            var age = today.DayNumber - DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, zone).DateTime).DayNumber;
            switch (age)
            {
                case <= 30: current += open; break;
                case <= 60: month += open; break;
                case <= 90: two += open; break;
                default: older += open; break;
            }
        }

        return new AccountSummary(balance, pending, patient, current, month, two, older);
    }

    public sealed record Installment(int Number, DateOnly Due, decimal Amount, decimal Paid, string Status);

    /// <summary>
    /// A plan's installments with what has been paid against each. Payments are applied to the oldest unpaid
    /// installment first, so staff never pick which installment a payment is for.
    /// </summary>
    public static IReadOnlyList<Installment> Schedule(decimal total, int months, DateOnly firstDue, decimal paid, DateOnly today)
    {
        months = Math.Max(1, months);
        var monthly = Math.Floor(total / months * 100) / 100;
        var last = total - monthly * (months - 1);
        var rows = new List<Installment>();
        for (var number = 1; number <= months; number++)
        {
            var amount = number == months ? last : monthly;
            var applied = Math.Min(paid, amount);
            paid -= applied;
            var due = firstDue.AddMonths(number - 1);
            var status = applied >= amount ? "Paid" : due < today ? "Overdue" : applied > 0 ? "Part paid" : "Due";
            rows.Add(new Installment(number, due, amount, applied, status));
        }

        return rows;
    }
}
