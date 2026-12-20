using DentalPMS.Api.Features.Clinical;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Infrastructure.Persistence;

/// <summary>One starting template per demo appointment type. The visit's own facts are added below this text.</summary>
internal static class NoteTemplateDemoSeed
{
    public static async Task ApplyAsync(PmsDbContext database, DateTimeOffset now, CancellationToken token)
    {
        if (await database.NoteTemplates.AnyAsync(token)) return;
        var author = DemoSeed.DemoId(1, 1);
        (int Type, string Name, string S, string O, string A, string P)[] templates =
        [
            (1, "Exam", "Chief complaint: none reported.", "Extraoral and intraoral soft tissue within normal limits. Oral cancer screening negative.",
                "", "Reviewed findings and options with the patient."),
            (2, "Hygiene visit", "Patient reports no changes. Brushing twice daily, flossing occasionally.",
                "Light supragingival calculus. Scaling and polish completed.", "Gingival health: ",
                "Oral hygiene instructions given. Recall in 6 months."),
            (3, "Restorative", "Patient here for planned treatment; consent reviewed.",
                "Anaesthetic: 2% lidocaine with 1:100,000 epinephrine, 1 carpule, infiltration. Isolation: rubber dam.",
                "", "Post-operative instructions given. Patient tolerated the procedure well."),
            (4, "Appliance delivery", "Patient here for appliance fit.", "Fit, occlusion and retention checked and adjusted chairside.",
                "", "Care and cleaning instructions given. Review in 2 weeks if any discomfort.")
        ];
        foreach (var item in templates)
        {
            var template = new NoteTemplate
            {
                Id = DemoSeed.DemoId(60, item.Type),
                Name = item.Name,
                AppointmentTypeId = DemoSeed.DemoId(9, item.Type),
                Subjective = item.S,
                Objective = item.O,
                Assessment = item.A,
                Plan = item.P
            };
            template.Initialize(author, now);
            database.NoteTemplates.Add(template);
        }

        await database.SaveChangesAsync(token);
    }
}
