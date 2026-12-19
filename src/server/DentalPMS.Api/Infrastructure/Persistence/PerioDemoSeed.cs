using System.Text.Json;
using DentalPMS.Api.Features.Clinical;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Infrastructure.Persistence;

/// <summary>
/// A finalized perio exam from about six months ago for two showcase patients, so a new charting has something to
/// compare against. Values are synthetic: mostly healthy 2–3 mm pockets with a few deeper sites around the molars.
/// </summary>
internal static class PerioDemoSeed
{
    public static async Task ApplyAsync(PmsDbContext database, DateTimeOffset now, CancellationToken token)
    {
        var hygienist = DemoSeed.DemoId(1, 10);
        foreach (var (number, missing, depthBias) in new[] { (106, new[] { 1, 16, 32 }, 1), (102, new[] { 1, 17 }, 0) })
        {
            var patient = DemoSeed.DemoId(7, number);
            if (!await database.Patients.AnyAsync(item => item.Id == patient, token) ||
                await database.PerioExams.AnyAsync(item => item.PatientId == patient, token))
                continue;

            var random = new Random(number);
            var teeth = Enumerable.Range(1, 32).Select(tooth =>
            {
                if (missing.Contains(tooth))
                    return new PerioTooth(tooth, true, new int?[6], new int?[6], new bool[6], new bool[6], null, null);
                var molar = tooth is 2 or 3 or 14 or 15 or 18 or 19 or 30 or 31;
                var depths = Enumerable.Range(0, 6).Select(site =>
                    (int?)Math.Clamp(2 + random.Next(0, 2) + (molar && site % 3 != 1 ? random.Next(0, 2 + depthBias) : 0), 1, 7)).ToArray();
                var bleeding = depths.Select(depth => depth >= 4 && random.Next(0, 3) > 0).ToArray();
                var recession = Enumerable.Range(0, 6).Select(_ => (int?)(molar ? random.Next(0, 2) : 0)).ToArray();
                return new PerioTooth(tooth, false, depths, recession, bleeding, new bool[6],
                    molar && depthBias > 0 ? 1 : 0, molar && tooth is 3 or 14 or 19 or 30 && depthBias > 0 ? 1 : null);
            }).ToList();
            var examinedAt = now.AddMonths(-6);
            var exam = new PerioExam
            {
                Id = Guid.NewGuid(),
                PatientId = patient,
                ExaminerId = hygienist,
                ExaminedAt = examinedAt,
                TeethJson = JsonSerializer.Serialize(teeth, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
                Notes = "Synthetic demo charting.",
                FinalizedAt = examinedAt,
                FinalizedById = hygienist
            };
            exam.Initialize(hygienist, examinedAt);
            database.PerioExams.Add(exam);
        }

        await database.SaveChangesAsync(token);
    }
}
