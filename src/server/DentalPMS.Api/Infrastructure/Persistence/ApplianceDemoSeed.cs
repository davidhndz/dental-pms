using DentalPMS.Api.Features.Appliances;
using DentalPMS.Api.Features.Manufacturing;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Features.Treatments;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Infrastructure.Persistence;

/// <summary>
/// Synthetic appliance catalog and equipment modelled on the kinds of dental appliances and printer families a
/// chairside production workflow handles. Materials, durations and workflow tags are illustrative placeholders that
/// an administrator edits. Nothing here is clinical guidance or real device data.
/// </summary>
internal static class ApplianceDemoSeed
{
    private sealed record Entry(int Index, string Code, string Name, decimal Fee, int ProcedureMinutes, string Category,
        string Material, string Tag, int Setup, int Print, int Unload, int PostProcess, int Buffer, bool Design);

    private static readonly Entry[] Catalog =
    [
        new(7, "D9944", "Night guard", 375m, 30, "Splints and guards", "Splint resin", "night-guard-resin", 10, 45, 5, 20, 60, false),
        new(10, "D9941", "Sports guard", 200m, 30, "Splints and guards", "Flexible guard resin", "sports-guard-resin", 10, 60, 5, 25, 60, false),
        new(11, "D8680", "Retainer", 300m, 20, "Ortho", "Clear ortho resin", "ortho-retainer-resin", 10, 40, 5, 20, 60, false),
        new(12, "IBT", "Indirect bonding tray", 250m, 20, "Ortho", "Flexible tray resin", "bonding-tray-resin", 10, 50, 5, 20, 60, false),
        new(13, "D0470", "Study or ortho model", 60m, 15, "Models", "Model resin", "model-resin", 10, 35, 5, 15, 60, false),
        new(14, "D6190", "Surgical guide", 450m, 30, "Surgical", "Surgical guide resin", "surgical-guide-resin", 15, 60, 10, 35, 120, true),
        new(15, "D2740", "Chairside crown or bridge", 1100m, 40, "Restorative", "Capsule-based restorative", "restorative-capsule", 10, 30, 5, 40, 15, true),
        new(16, "D5110", "Denture or hybrid", 1800m, 40, "Prosthetic", "Denture resin", "denture-resin", 20, 240, 15, 60, 120, true)
    ];

    public static async Task ApplyAsync(PmsDbContext database, DateTimeOffset now, CancellationToken token)
    {
        var deliveryType = DemoSeed.DemoId(9, 4);
        if (!await database.AppointmentTypes.AnyAsync(item => item.Id == deliveryType, token)) return;

        foreach (var entry in Catalog)
        {
            var id = DemoSeed.DemoId(10, entry.Index);
            if (!await database.Procedures.AnyAsync(item => item.Id == id, token))
            {
                var procedure = new ProcedureCatalogItem
                {
                    Id = id,
                    Code = entry.Code,
                    Name = entry.Name,
                    Fee = entry.Fee,
                    DurationMinutes = entry.ProcedureMinutes
                };
                procedure.Initialize(null, now);
                database.Procedures.Add(procedure);
            }

            if (!await database.ApplianceProfiles.AnyAsync(item => item.Id == id, token))
            {
                var profile = new ApplianceProfile
                {
                    Id = id,
                    Category = entry.Category,
                    Material = entry.Material,
                    CompatibilityTag = entry.Tag,
                    SetupMinutes = entry.Setup,
                    PrintMinutes = entry.Print,
                    UnloadMinutes = entry.Unload,
                    PostProcessMinutes = entry.PostProcess,
                    DeliveryAppointmentTypeId = deliveryType,
                    DeliveryBufferMinutes = entry.Buffer,
                    NeedsDesign = entry.Design
                };
                profile.Initialize(null, now);
                database.ApplianceProfiles.Add(profile);
            }
        }

        // The demo in-network schedule covers the appliances too, at about 80% of the office fee.
        var ppo = DemoSeed.DemoId(45, 1);
        if (await database.FeeSchedules.AnyAsync(item => item.Id == ppo, token))
        {
            foreach (var entry in Catalog)
            {
                var id = DemoSeed.DemoId(10, entry.Index);
                if (!await database.FeeScheduleEntries.AnyAsync(item => item.ScheduleId == ppo && item.ProcedureId == id, token))
                    database.FeeScheduleEntries.Add(new FeeScheduleEntry { ScheduleId = ppo, ProcedureId = id, Fee = decimal.Round(entry.Fee * 0.8m, 0) });
            }
        }

        await database.SaveChangesAsync(token);
        if (await database.Printers.AnyAsync(item => item.Id == DemoSeed.DemoId(25, 3), token)) return;

        var resinTags = Catalog.Where(item => item.Tag != "restorative-capsule").Select(item => item.Tag).ToArray();
        var compactTags = new[] { "night-guard-resin", "ortho-retainer-resin", "model-resin" };
        (int Index, string Name, string[] Tags)[] printers =
        [
            (3, "Pro 2 class production printer", resinTags),
            (4, "NanoPrint class chairside printer", compactTags),
            (5, "Midas class capsule press", ["restorative-capsule"])
        ];
        foreach (var (index, name, tags) in printers)
        {
            database.Printers.Add(new Printer
            {
                Id = DemoSeed.DemoId(25, index),
                ResourceId = AddResource(database, 4 + index - 3, "Printer"),
                Name = name,
                CompatibilityTags = tags
            });
        }

        database.PostProcessingStations.Add(new PostProcessingStation
        {
            Id = DemoSeed.DemoId(26, 2),
            ResourceId = AddResource(database, 7, "PostProcessingStation"),
            Name = "ProWash and ProCure class finishing station"
        });
        var qualified = new[] { DemoSeed.DemoId(1, 1), DemoSeed.DemoId(1, 3) };
        foreach (var staff in await database.Staff.Where(item => qualified.Contains(item.Id) && item.Active).ToListAsync(token))
        {
            foreach (var tag in Catalog.Select(item => item.Tag))
            {
                foreach (var type in Enum.GetValues<ProductionTaskType>())
                {
                    database.StaffQualifications.Add(new StaffQualification { StaffId = staff.Id, TaskType = type, CompatibilityTag = tag });
                }
            }
        }

        await database.SaveChangesAsync(token);
    }

    private static Guid AddResource(PmsDbContext database, int index, string type)
    {
        var id = DemoSeed.DemoId(24, index);
        database.Resources.Add(new SchedulableResource { Id = id, Type = type });
        for (var day = DayOfWeek.Monday; day <= DayOfWeek.Friday; day++)
        {
            database.ResourceAvailability.Add(new ResourceAvailability
            {
                Id = Guid.NewGuid(),
                ResourceId = id,
                DayOfWeek = day,
                LocalStart = new TimeOnly(8, 0),
                LocalEnd = new TimeOnly(17, 0)
            });
        }

        return id;
    }
}
