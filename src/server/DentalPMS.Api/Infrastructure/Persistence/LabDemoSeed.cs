using DentalPMS.Api.Features.Labs;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Infrastructure.Persistence;

/// <summary>Two made-up outside labs and three cases at different stages, one of them at risk.</summary>
internal static class LabDemoSeed
{
    public static async Task ApplyAsync(PmsDbContext database, DateTimeOffset now, CancellationToken token)
    {
        if (await database.OutsideLabs.AnyAsync(token)) return;
        var actor = DemoSeed.DemoId(1, 1);
        var crowns = new OutsideLab { Id = DemoSeed.DemoId(61, 1), Name = "Bayside Dental Lab", Phone = "(555) 010-4410", TurnaroundDays = 10 };
        var ortho = new OutsideLab { Id = DemoSeed.DemoId(61, 2), Name = "Northgate Ortho Lab", Phone = "(555) 010-7720", TurnaroundDays = 7 };
        crowns.Initialize(actor, now.AddMonths(-6));
        ortho.Initialize(actor, now.AddMonths(-6));
        database.OutsideLabs.AddRange(crowns, ortho);

        (int Patient, OutsideLab Lab, string Work, int? Tooth, LabCaseStatus Status, int SentDaysAgo, int DueInDays)[] cases =
        [
            (102, crowns, "Porcelain crown (lab)", 3, LabCaseStatus.Sent, 6, 4),
            (103, ortho, "Clear retainer set", null, LabCaseStatus.Sent, 9, -1),
            (104, crowns, "Bridge, 3 units (lab)", 13, LabCaseStatus.ToSend, 0, 10)
        ];
        var index = 1;
        foreach (var item in cases)
        {
            var patient = DemoSeed.DemoId(7, item.Patient);
            if (!await database.Patients.AnyAsync(row => row.Id == patient, token)) continue;
            var created = new LabCase
            {
                Id = DemoSeed.DemoId(62, index++),
                PatientId = patient,
                LabId = item.Lab.Id,
                Description = item.Work,
                ToothNumber = item.Tooth,
                Status = item.Status,
                SentAt = item.Status == LabCaseStatus.Sent ? now.AddDays(-item.SentDaysAgo) : null,
                DueBack = now.AddDays(item.DueInDays)
            };
            created.Initialize(actor, now.AddDays(-Math.Max(item.SentDaysAgo, 3)));
            database.LabCases.Add(created);
        }

        await database.SaveChangesAsync(token);
    }
}
