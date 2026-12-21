using DentalPMS.Api.Features.Billing;
using DentalPMS.Api.Features.Claims;
using DentalPMS.Api.Features.Clinical;
using DentalPMS.Api.Features.Insurance;
using DentalPMS.Api.Features.Practice;
using DentalPMS.Api.Features.Treatments;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Infrastructure.Persistence;

/// <summary>
/// Gives the claims screen a pipeline to show: past insured visits whose claims were paid, one the payer denied (a
/// crown sent without an X-ray, so it waits on review), claims still waiting on the payer, and fresh drafts. Then it
/// checks eligibility for the coming visits. Everything here is synthetic and goes through the simulated clearinghouse.
/// </summary>
internal static class ClaimsDemoSeed
{
    private sealed record Visit(int DaysAgo, (string Code, int? Tooth, ToothSurface[] Surfaces)[] Procedures);

    public static async Task ApplyAsync(IServiceProvider services, CancellationToken token)
    {
        var database = services.GetRequiredService<PmsDbContext>();
        var claims = services.GetRequiredService<ClaimService>();
        var clock = services.GetRequiredService<TimeProvider>();
        var now = clock.GetUtcNow();

        if (!await database.Appointments.AnyAsync(item => item.Id == DemoSeed.DemoId(14, 101), token))
        {
            var billing = DemoSeed.DemoId(1, 13);
            Visit[] paidStage =
            [
                new(40, [("D0120", null, []), ("D1110", null, [])]),
                new(36, [("D2391", 19, [ToothSurface.Occlusal])]),
                new(33, [("D2750", 3, [])])
            ];
            Visit[] waitingStage = [new(13, [("D0150", null, [])]), new(9, [("D7140", 32, [])])];
            Visit[] draftStage = [new(2, [("D0120", null, []), ("D1110", null, [])])];

            var patients = await database.Patients.AsNoTracking()
                .Where(item => database.PatientCoverages.Any(coverage => coverage.PatientId == item.Id &&
                                   coverage.Rank == CoverageRank.Primary && coverage.EndedAt == null))
                .Where(item => item.Active && item.PrimaryProviderId != null && item.Id != DemoSeed.DemoId(7, 12) &&
                               string.Compare(item.PatientNumber, "PT-1100") < 0)
                .OrderBy(item => item.PatientNumber)
                .Select(item => new { item.Id, item.ResourceId, Provider = item.PrimaryProviderId!.Value })
                .Take(paidStage.Length + waitingStage.Length + draftStage.Length).ToListAsync(token);
            if (patients.Count == paidStage.Length + waitingStage.Length + draftStage.Length)
            {
                var number = 100;
                var queue = new Queue<(Guid Id, Guid ResourceId, Guid Provider)>(patients.Select(item => (item.Id, item.ResourceId, item.Provider)));

                await AddVisitsAsync(paidStage);
                await claims.BuildAsync(null, token);
                await claims.SendAsync(null, token);
                await claims.ReceiveAsync(billing, token);

                await AddVisitsAsync(waitingStage);
                await claims.BuildAsync(null, token);
                await claims.SendAsync(null, token);

                await AddVisitsAsync(draftStage);

                async Task AddVisitsAsync(Visit[] visits)
                {
                    foreach (var visit in visits)
                    {
                        number++;
                        var patient = queue.Dequeue();
                        await AddVisitAsync(database, patient, visit, number, now, token);
                    }

                    await database.SaveChangesAsync(token);
                }
            }
        }

        // The demo's own completed work (and the drafts above) become claims; eligibility runs for the coming visits.
        await claims.BuildAsync(null, token);
        await claims.CheckEligibilityAsync(3, token);
    }

    private static async Task AddVisitAsync(PmsDbContext database, (Guid Id, Guid ResourceId, Guid Provider) patient,
        Visit visit, int number, DateTimeOffset now, CancellationToken token)
    {
        var provider = await database.Providers.Include(item => item.Staff).SingleAsync(item => item.Id == patient.Provider, token);
        var room = await database.Operatories.OrderBy(item => item.Id).FirstAsync(token);
        var type = DemoSeed.DemoId(9, 1);
        var codes = visit.Procedures.Select(item => item.Code).ToArray();
        var catalog = await database.Procedures.Where(item => codes.Contains(item.Code)).ToDictionaryAsync(item => item.Code, token);
        if (catalog.Count != codes.Distinct().Count()) return;

        Guid[] resources = [patient.ResourceId, provider.Staff.ResourceId, room.ResourceId];
        var minutes = Math.Max(30, visit.Procedures.Sum(item => catalog[item.Code].DurationMinutes));
        var start = await FreeStartAsync(database, now, visit.DaysAgo, resources, minutes, token);
        if (start is null) return;
        var end = start.Value.AddMinutes(minutes);
        var actor = provider.StaffId;
        var appointment = WorkflowDemoSeed.CreateVisit(database, patient.Id, provider.Id, room.Id, type, resources,
            start.Value, end, actor, DemoSeed.DemoId(14, number));

        var benefits = await BenefitLedger.ForPatientAsync(database, patient.Id, end, token);
        foreach (var (code, tooth, surfaces) in visit.Procedures)
        {
            var item = catalog[code];
            var procedure = new CompletedProcedure
            {
                Id = Guid.NewGuid(),
                PatientId = patient.Id,
                AppointmentId = appointment.Id,
                ProviderId = provider.Id,
                RecordedById = actor,
                CatalogId = item.Id,
                ProcedureName = item.Name,
                ProcedureCode = code,
                Fee = item.Fee,
                ToothNumber = tooth,
                Surfaces = surfaces,
                RequestId = Guid.NewGuid(),
                RequestFingerprint = "synthetic",
                CompletedAt = end.AddMinutes(-1)
            };
            database.CompletedProcedures.Add(procedure);
            database.LedgerTransactions.Add(new LedgerTransaction
            {
                Id = Guid.NewGuid(),
                PatientId = patient.Id,
                ProcedureId = procedure.Id,
                Type = LedgerKind.ProcedureCharge,
                Amount = procedure.Fee,
                InsuranceEstimate = benefits.Next(procedure.Fee, code).InsurancePays,
                Description = procedure.ProcedureName,
                TransactionAt = end,
                RecordedAt = end,
                RecordedById = actor,
                RequestId = Guid.NewGuid(),
                RequestFingerprint = "synthetic"
            });
        }
    }

    // The first weekday hour on or before the given day when none of the visit's people or rooms is booked.
    private static async Task<DateTimeOffset?> FreeStartAsync(PmsDbContext database, DateTimeOffset now, int daysAgo,
        Guid[] resources, int minutes, CancellationToken token)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(await database.Practice.Select(item => item.Timezone).SingleAsync(token));
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        for (var offset = daysAgo; offset < daysAgo + 7; offset++)
        {
            var day = today.AddDays(-offset);
            if (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) continue;
            foreach (var hour in new[] { 8, 10, 13, 15 })
            {
                var local = day.ToDateTime(new TimeOnly(hour, 0));
                if (zone.IsInvalidTime(local) || zone.IsAmbiguousTime(local)) continue;
                var start = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local, zone));
                var end = start.AddMinutes(minutes);
                var taken = await database.Reservations.AnyAsync(item => resources.Contains(item.ResourceId) &&
                    item.ReleasedAt == null && item.StartAt < end && item.EndAt > start, token);
                if (!taken) return start;
            }
        }

        return null;
    }
}
