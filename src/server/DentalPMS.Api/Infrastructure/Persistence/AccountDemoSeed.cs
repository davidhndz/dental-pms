using DentalPMS.Api.Features.Billing;
using DentalPMS.Api.Features.Patients;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Infrastructure.Persistence;

/// <summary>
/// Two demo families with older balances and a payment plan, so the family account, aging and statement have
/// something to show. Everything here is synthetic.
/// </summary>
internal static class AccountDemoSeed
{
    public static async Task ApplyAsync(PmsDbContext database, DateTimeOffset now, CancellationToken token)
    {
        var owen = DemoSeed.DemoId(7, 106);
        var jordan = DemoSeed.DemoId(7, 102);
        if (!await database.Patients.AnyAsync(item => item.Id == owen, token) ||
            await database.Patients.AnyAsync(item => item.Id == DemoSeed.DemoId(7, 201), token)) return;

        var desk = DemoSeed.DemoId(1, 2);
        var provider = await database.Patients.Where(item => item.Id == owen).Select(item => item.PrimaryProviderId).SingleAsync(token);
        var mia = Dependent(201, "Mia", "Takahashi", new DateOnly(2016, 5, 14), owen);
        var ken = Dependent(202, "Ken", "Takahashi", new DateOnly(1981, 9, 2), owen);
        var riley = Dependent(203, "Riley", "Ellison", new DateOnly(2018, 3, 21), jordan);
        await database.SaveChangesAsync(token);

        var number = 0;
        Entry(mia, LedgerKind.DebitAdjustment, 180m, "Balance from previous office (demo)", null, 80);
        Entry(owen, LedgerKind.DebitAdjustment, 350m, "Night guard, patient share (demo)", null, 45);
        Entry(owen, LedgerKind.Payment, 100m, "Payment recorded", PaymentMethod.Card, 20);
        Entry(riley, LedgerKind.DebitAdjustment, 90m, "Sealants, patient share (demo)", null, 100);

        // A plan the family started five weeks ago: one payment made since, so the second installment is overdue.
        database.PaymentPlans.Add(AccountEndpoints.Create(owen, "Night guard and Mia's balance: 6 payments of $100.00", 600m, 6,
            DateOnly.FromDateTime(now.AddDays(-35).UtcDateTime), null, desk, now.AddDays(-35)));
        await database.SaveChangesAsync(token);

        Guid Dependent(int index, string first, string last, DateOnly birth, Guid guarantor)
        {
            var resource = new SchedulableResource { Id = DemoSeed.DemoId(8, index), Type = "Patient" };
            var patient = new Patient
            {
                Id = DemoSeed.DemoId(7, index),
                ResourceId = resource.Id,
                Resource = resource,
                PatientNumber = $"PT-{1000 + index}",
                FirstName = first,
                LastName = last,
                SearchName = PatientSearch.Normalize($"{first} {last}"),
                BirthDate = birth,
                PrimaryProviderId = provider,
                GuarantorId = guarantor
            };
            patient.Initialize(desk, now.AddDays(-120));
            database.Patients.Add(patient);
            return patient.Id;
        }

        void Entry(Guid patient, LedgerKind type, decimal amount, string description, PaymentMethod? method, int daysAgo)
        {
            number++;
            var at = now.AddDays(-daysAgo);
            database.LedgerTransactions.Add(new LedgerTransaction
            {
                Id = DemoSeed.DemoId(49, number),
                PatientId = patient,
                Type = type,
                Amount = amount,
                Description = description,
                PaymentMethod = method,
                TransactionAt = at,
                RecordedAt = at,
                RecordedById = desk,
                RequestId = DemoSeed.DemoId(49, 100 + number),
                RequestFingerprint = RequestIdentity.Fingerprint(DemoSeed.DemoId(49, number))
            });
        }
    }
}
