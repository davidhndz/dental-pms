using System.Net.Http.Json;
using System.Text.Json;
using DentalPMS.Api.Features.Billing;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Features.Treatments;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DentalPMS.Tests;

public sealed class DashboardTests(PmsTestHost host) : IClassFixture<PmsTestHost>
{
    [Fact]
    public async Task DashboardUsesPracticeDay_ActualProduction_NetReceiptsAndPositiveAccountBalances()
    {
        await using var scope = host.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
        var date = new DateTimeOffset(2026, 3, 8, 8, 0, 0, TimeSpan.Zero);
        var patient = Id(7, 6);
        var creditPatient = Id(7, 7);
        var inside = Procedure(database, patient, date.AddMinutes(30), 250);
        var previous = Procedure(database, creditPatient, date.AddMinutes(-30), 100);
        var next = Procedure(database, creditPatient, date.AddHours(23), 40);
        Charge(database, inside);
        Charge(database, previous);
        Charge(database, next);
        Add(database, patient, LedgerKind.Payment, 100, date.AddHours(22));
        var refunded = Add(database, patient, LedgerKind.Payment, 20, date.AddHours(21));
        Add(database, patient, LedgerKind.PaymentReversal, 20, date.AddHours(22), reference: refunded.Id);
        Add(database, patient, LedgerKind.Payment, 30, date.AddHours(23));
        Add(database, creditPatient, LedgerKind.CreditAdjustment, 200, date);
        await database.SaveChangesAsync();

        using var admin = await host.SignInAsAsync("admin");
        using var desk = await host.SignInAsAsync("frontdesk");
        using var provider = await host.SignInAsAsync("provider");
        var dashboard = await admin.GetFromJsonAsync<JsonElement>("/api/v1/dashboard?date=2026-03-08");
        var financial = dashboard.GetProperty("financial");
        Assert.Equal("250.00", financial.GetProperty("production").GetString());
        Assert.Equal("100.00", financial.GetProperty("collections").GetString());
        Assert.Equal("120.00", financial.GetProperty("outstanding").GetString());
        Assert.Equal("100.00", financial.GetProperty("trend")[5].GetProperty("production").GetString());
        Assert.Equal(1, dashboard.GetProperty("completed").GetProperty("count").GetInt32());

        var receptionist = await desk.GetFromJsonAsync<JsonElement>("/api/v1/dashboard?date=2026-03-08");
        var clinician = await provider.GetFromJsonAsync<JsonElement>("/api/v1/dashboard?date=2026-03-08");
        Assert.Equal(JsonValueKind.Null, receptionist.GetProperty("financial").ValueKind);
        Assert.Equal(JsonValueKind.Null, clinician.GetProperty("financial").ValueKind);
    }

    private static CompletedProcedure Procedure(PmsDbContext database, Guid patient, DateTimeOffset completed, decimal fee)
    {
        var visit = new Appointment
        {
            Id = Guid.NewGuid(),
            PatientId = patient,
            ProviderId = Id(4, 1),
            OperatoryId = Id(6, 1),
            AppointmentTypeId = Id(9, 1),
            ScheduledStart = completed.AddMinutes(10),
            ScheduledEnd = completed.AddMinutes(40)
        };
        var actor = Id(1, 3);
        visit.Initialize(actor, completed.AddHours(-1));
        visit.TryTransition(AppointmentStatus.CheckedIn, actor, completed.AddMinutes(-25), null);
        visit.TryTransition(AppointmentStatus.InTreatment, actor, completed.AddMinutes(-20), null);
        visit.TryTransition(AppointmentStatus.Completed, actor, completed, null);
        database.Appointments.Add(visit);
        var item = new CompletedProcedure
        {
            Id = Guid.NewGuid(),
            RequestId = Guid.NewGuid(),
            RequestFingerprint = "synthetic",
            PatientId = patient,
            AppointmentId = visit.Id,
            ProviderId = visit.ProviderId,
            RecordedById = actor,
            CatalogId = Id(10, 4),
            ProcedureName = "Synthetic report procedure",
            Fee = fee,
            CompletedAt = completed
        };
        database.CompletedProcedures.Add(item);
        return item;
    }

    private static void Charge(PmsDbContext database, CompletedProcedure procedure) =>
        Add(database, procedure.PatientId, LedgerKind.ProcedureCharge, procedure.Fee, procedure.CompletedAt, procedure.Id);

    private static LedgerTransaction Add(PmsDbContext database, Guid patient, LedgerKind type, decimal amount,
        DateTimeOffset bookedAt, Guid? procedure = null, Guid? reference = null)
    {
        var transaction = new LedgerTransaction
        {
            Id = Guid.NewGuid(),
            RequestId = Guid.NewGuid(),
            RequestFingerprint = "synthetic",
            PatientId = patient,
            Type = type,
            Amount = amount,
            Description = "Synthetic report entry",
            ProcedureId = procedure,
            ReferenceTransactionId = reference,
            TransactionAt = bookedAt,
            RecordedAt = bookedAt,
            RecordedById = Id(1, 2),
            PaymentMethod = type == LedgerKind.Payment ? PaymentMethod.Cash : null
        };
        database.LedgerTransactions.Add(transaction);
        return transaction;
    }

    private static Guid Id(int group, int number) => Guid.Parse($"da100000-0000-4000-8{group:x3}-{number:D12}");
}
