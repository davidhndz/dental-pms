using DentalPMS.Api.Features.Manufacturing;
using DentalPMS.Api.Features.Practice;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Features.Treatments;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Infrastructure.Persistence;

internal static class ProductionDemoSeed
{
    public static async Task ApplyAsync(PmsDbContext database, DateTimeOffset now, CancellationToken token)
    {
        var firstPrinter = DemoSeed.DemoId(25, 1);
        if (!await database.Printers.AnyAsync(item => item.Id == firstPrinter, token))
        {
            for (var index = 1; index <= 2; index++)
            {
                var resource = AddEquipmentResource(database, index, "Printer");
                database.Printers.Add(new Printer
                {
                    Id = DemoSeed.DemoId(25, index),
                    ResourceId = resource,
                    Name = $"Demo printer {index}",
                    CompatibilityTags = ["demo-model"]
                });
            }

            database.PostProcessingStations.Add(new PostProcessingStation
            {
                Id = DemoSeed.DemoId(26, 1),
                ResourceId = AddEquipmentResource(database, 3, "PostProcessingStation"),
                Name = "Demo finishing station"
            });
            var qualificationStaff = new[] { DemoSeed.DemoId(1, 1), DemoSeed.DemoId(1, 3) };
            foreach (var staff in await database.Staff.Where(item => qualificationStaff.Contains(item.Id) && item.Active).ToListAsync(token))
            {
                database.StaffQualifications.AddRange(Enum.GetValues<ProductionTaskType>().Select(type => new StaffQualification
                {
                    StaffId = staff.Id,
                    TaskType = type,
                    CompatibilityTag = "demo-model"
                }));
                if (!await database.ResourceAvailability.AnyAsync(item => item.ResourceId == staff.ResourceId, token))
                    AddHours(database, staff.ResourceId);
            }

            await database.SaveChangesAsync(token);
        }

        var requirementId = DemoSeed.DemoId(27, 1);
        if (await database.FabricationRequirements.AnyAsync(item => item.Id == requirementId, token)) return;

        var treatment = await database.TreatmentItems.Include(item => item.Plan).SingleOrDefaultAsync(item =>
            item.Id == DemoSeed.DemoId(17, 2) && item.Status == TreatmentStatus.Accepted, token);
        var provider = await database.Providers.Include(item => item.Staff).SingleOrDefaultAsync(item =>
            item.Id == DemoSeed.DemoId(4, 1) && item.Active && item.Staff.Active, token);
        var patient = await database.Patients.SingleOrDefaultAsync(item => treatment != null &&
            item.Id == treatment.Plan.PatientId && item.Active, token);
        var room = await database.Operatories.SingleOrDefaultAsync(item => item.Id == DemoSeed.DemoId(6, 1) && item.Active, token);
        var type = await database.AppointmentTypes.SingleOrDefaultAsync(item => item.Id == DemoSeed.DemoId(9, 1) && item.Active, token);
        if (treatment is null || patient is null || provider is null || room is null || type is null) return;

        Guid[] resources = [patient.ResourceId, provider.Staff.ResourceId, room.ResourceId];
        var start = await FindDeliveryAsync(database, now, resources, type.DefaultDurationMinutes, token);
        if (start is null) return;

        var staffId = provider.StaffId;
        var visit = new Appointment
        {
            Id = DemoSeed.DemoId(28, 1),
            PatientId = patient.Id,
            ProviderId = provider.Id,
            OperatoryId = room.Id,
            AppointmentTypeId = type.Id,
            ScheduledStart = start.Value,
            ScheduledEnd = start.Value.AddMinutes(type.DefaultDurationMinutes)
        };
        visit.Initialize(staffId, now);
        database.Appointments.Add(visit);
        database.AppointmentEvents.Add(new AppointmentStatusEvent
        {
            Id = Guid.NewGuid(),
            AppointmentId = visit.Id,
            NewStatus = AppointmentStatus.Scheduled,
            ChangedAt = now,
            ChangedById = staffId
        });
        database.Reservations.AddRange(resources.Select(resource => new ResourceReservation
        {
            Id = Guid.NewGuid(),
            ResourceId = resource,
            AppointmentId = visit.Id,
            StartAt = visit.ScheduledStart,
            EndAt = visit.ScheduledEnd
        }));

        var requirement = new FabricationRequirement
        {
            Id = requirementId,
            TreatmentItemId = treatment.Id,
            DeliveryAppointmentId = visit.Id,
            CompatibilityTag = "demo-model",
            RequiredBy = visit.ScheduledStart
        };
        requirement.Initialize(staffId, now);
        database.FabricationRequirements.Add(requirement);
        var job = new PrintJob
        {
            Id = DemoSeed.DemoId(29, 1),
            FabricationRequirementId = requirementId,
            AttemptNumber = 1,
            SetupMinutes = 10,
            PrintMinutes = 45,
            UnloadMinutes = 5,
            PostProcessMinutes = 20
        };
        job.Initialize(staffId, now);
        database.PrintJobs.Add(job);
        await database.SaveChangesAsync(token);
    }

    private static Guid AddEquipmentResource(PmsDbContext database, int index, string type)
    {
        var id = DemoSeed.DemoId(24, index);
        database.Resources.Add(new SchedulableResource { Id = id, Type = type });
        AddHours(database, id);
        return id;
    }

    private static void AddHours(PmsDbContext database, Guid resource)
    {
        for (var day = DayOfWeek.Monday; day <= DayOfWeek.Friday; day++)
        {
            database.ResourceAvailability.Add(new ResourceAvailability
            {
                Id = Guid.NewGuid(),
                ResourceId = resource,
                DayOfWeek = day,
                LocalStart = new TimeOnly(8, 0),
                LocalEnd = new TimeOnly(17, 0)
            });
        }
    }

    private static async Task<DateTimeOffset?> FindDeliveryAsync(
        PmsDbContext database, DateTimeOffset now, Guid[] resources, int minutes, CancellationToken token)
    {
        var timezone = await database.Practice.Select(item => item.Timezone).SingleAsync(token);
        var zone = TimeZoneInfo.FindSystemTimeZoneById(timezone);
        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        var practiceHours = await database.PracticeHours.Select(item =>
            new WeeklyHours(item.DayOfWeek, item.LocalStart, item.LocalEnd)).ToListAsync(token);
        var providerHours = await database.ResourceAvailability.Where(item => item.ResourceId == resources[1])
            .Select(item => new WeeklyHours(item.DayOfWeek, item.LocalStart, item.LocalEnd)).ToListAsync(token);
        for (var offset = 7; offset < 21; offset++)
        {
            var local = day.AddDays(offset).ToDateTime(new TimeOnly(14, 0));
            if (zone.IsInvalidTime(local) || zone.IsAmbiguousTime(local)) continue;

            var start = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local, zone));
            var end = start.AddMinutes(minutes);
            if (!ScheduleTime.Covers(practiceHours, start, end, zone) || !ScheduleTime.Covers(providerHours, start, end, zone))
                continue;

            var busy = await database.Reservations.AnyAsync(item => resources.Contains(item.ResourceId) &&
                item.ReleasedAt == null && item.StartAt < end && item.EndAt > start, token);
            var blocked = await database.ResourceUnavailability.AnyAsync(item => resources.Contains(item.ResourceId) &&
                item.StartAt < end && item.EndAt > start, token);
            if (!busy && !blocked) return start;
        }

        return null;
    }
}
