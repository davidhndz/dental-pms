using DentalPMS.Api.Features.Clinical;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Infrastructure.Persistence;

/// <summary>
/// A realistic charted mouth for the two showcase patients, so the drawn tooth chart has existing work, problems
/// and missing teeth to show. Missing teeth match their scans and X-rays.
/// </summary>
internal static class ChartDemoSeed
{
    private sealed record Entry(int Tooth, ToothCondition Condition, ToothSurface[] Surfaces, string? Note = null);

    public static async Task ApplyAsync(PmsDbContext database, DateTimeOffset now, CancellationToken token)
    {
        if (await database.ToothFindings.AnyAsync(item => item.Id == DemoSeed.DemoId(63, 1), token)) return;
        var author = DemoSeed.DemoId(1, 3);
        var provider = DemoSeed.DemoId(4, 1);
        var examined = now.AddDays(-30);
        var number = 0;
        var charts = new (int Patient, int[] Missing, Entry[] Entries)[]
        {
            (106, [1, 16, 32],
            [
                new(2, ToothCondition.ExistingRestoration, [ToothSurface.Mesial, ToothSurface.Occlusal], "Composite, sound margins."),
                new(3, ToothCondition.Crown, []),
                new(3, ToothCondition.RootCanal, [], "Treated in 2019, no symptoms."),
                new(8, ToothCondition.Fracture, [ToothSurface.Incisal], "Small chip on the incisal edge."),
                new(13, ToothCondition.Implant, [], "Implant with crown, placed 2021."),
                new(14, ToothCondition.ExistingRestoration, [ToothSurface.Distal, ToothSurface.Occlusal]),
                new(15, ToothCondition.ExistingRestoration, [ToothSurface.Occlusal]),
                new(18, ToothCondition.ExistingRestoration, [ToothSurface.Occlusal, ToothSurface.Facial]),
                new(19, ToothCondition.Decay, [ToothSurface.Distal, ToothSurface.Occlusal], "Recurrent decay under the old filling."),
                new(30, ToothCondition.Wear, [], "Flattened cusps, likely grinding."),
                new(31, ToothCondition.ExistingRestoration, [ToothSurface.Mesial, ToothSurface.Occlusal, ToothSurface.Distal])
            ]),
            (102, [1, 17],
            [
                new(4, ToothCondition.Decay, [ToothSurface.Occlusal]),
                new(9, ToothCondition.Watch, [], "Slight discolouration, check next visit."),
                new(20, ToothCondition.ExistingRestoration, [ToothSurface.Mesial, ToothSurface.Occlusal, ToothSurface.Distal]),
                new(30, ToothCondition.ExistingRestoration, [ToothSurface.Occlusal]),
                new(31, ToothCondition.Crown, [])
            ])
        };

        foreach (var (patientNumber, missing, entries) in charts)
        {
            var patient = DemoSeed.DemoId(7, patientNumber);
            if (!await database.Patients.AnyAsync(item => item.Id == patient, token)) continue;
            foreach (var tooth in missing)
                Add(database, ++number, patient, author, tooth, ToothCondition.Missing, [], null, examined);
            foreach (var entry in entries)
                Add(database, ++number, patient, author, entry.Tooth, entry.Condition, entry.Surfaces, entry.Note, examined);
            for (var tooth = 1; tooth <= 32; tooth++)
            {
                if (missing.Contains(tooth)) continue;
                database.ToothExaminations.Add(new ToothExamination
                {
                    Id = Guid.NewGuid(),
                    PatientId = patient,
                    ToothNumber = tooth,
                    ProviderId = provider,
                    ExaminedAt = examined
                });
            }
        }

        await database.SaveChangesAsync(token);
    }

    private static void Add(PmsDbContext database, int number, Guid patient, Guid author, int tooth, ToothCondition condition,
        ToothSurface[] surfaces, string? note, DateTimeOffset at) =>
        database.ToothFindings.Add(new ToothFinding
        {
            Id = DemoSeed.DemoId(63, number),
            PatientId = patient,
            ToothNumber = tooth,
            AuthorId = author,
            Condition = condition,
            Surfaces = surfaces,
            Note = note,
            RecordedAt = at
        });
}
