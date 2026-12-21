using DentalPMS.Api.Features.Billing;
using DentalPMS.Api.Features.Clinical;
using DentalPMS.Api.Features.Practice;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Features.Treatments;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Infrastructure.Persistence;

internal static class WorkflowDemoSeed
{
    public static async Task ApplyAsync(PmsDbContext database, DateTimeOffset now, CancellationToken token)
    {
        var planId = DemoSeed.DemoId(16, 1);
        if (await database.TreatmentPlans.AnyAsync(item => item.Id == planId, token))
        {
            return;
        }

        var patient = await database.Patients.SingleOrDefaultAsync(item => item.Id == DemoSeed.DemoId(7, 12) && item.Active, token);
        var provider = await database.Providers.Include(item => item.Staff).SingleOrDefaultAsync(
            item => item.Id == DemoSeed.DemoId(4, 1) && item.Active && item.Staff.Active, token);
        var room = await database.Operatories.SingleOrDefaultAsync(item => item.Id == DemoSeed.DemoId(6, 1) && item.Active, token);
        var type = await database.AppointmentTypes.SingleOrDefaultAsync(item => item.Id == DemoSeed.DemoId(9, 1) && item.Active, token);
        var restoration = await database.Procedures.SingleOrDefaultAsync(item => item.Id == DemoSeed.DemoId(10, 4) && item.Active, token);
        var followUp = await database.Procedures.SingleOrDefaultAsync(item => item.Id == DemoSeed.DemoId(10, 7) && item.Active, token);
        if (patient is null || provider is null || room is null || type is null || restoration is null || followUp is null)
        {
            return;
        }

        Guid[] resources = [patient.ResourceId, provider.Staff.ResourceId, room.ResourceId];
        var minutes = Math.Max(type.DefaultDurationMinutes, restoration.DurationMinutes);
        var slot = await FindSlotAsync(database, now, resources, minutes, token);
        if (slot is null)
        {
            return;
        }

        var start = slot.Value;
        var end = start.AddMinutes(minutes);
        var actor = provider.StaffId;
        var actualEnd = end.AddMinutes(-1);
        var plan = new TreatmentPlan { Id = planId, PatientId = patient.Id, ProviderId = provider.Id, Name = "Synthetic demonstration plan" };
        plan.Initialize(actor, start.AddMinutes(-3));
        database.TreatmentPlans.Add(plan);

        var appointment = CreateVisit(database, patient.Id, provider.Id, room.Id, type.Id, resources, start, end, actor);
        var decay = new ToothFinding
        {
            Id = DemoSeed.DemoId(18, 1),
            PatientId = patient.Id,
            ToothNumber = 30,
            AuthorId = actor,
            Condition = ToothCondition.Decay,
            Surfaces = [ToothSurface.Occlusal],
            Note = "Synthetic charting example before treatment.",
            RecordedAt = start.AddMinutes(-3)
        };
        var restored = new ToothFinding
        {
            Id = DemoSeed.DemoId(18, 2),
            PatientId = patient.Id,
            ToothNumber = 30,
            AuthorId = actor,
            Condition = ToothCondition.ExistingRestoration,
            Surfaces = decay.Surfaces,
            SupersedesId = decay.Id,
            RecordedAt = actualEnd
        };
        database.ToothFindings.AddRange(decay, restored);
        database.ToothExaminations.Add(new ToothExamination
        {
            Id = DemoSeed.DemoId(19, 1),
            PatientId = patient.Id,
            ProviderId = provider.Id,
            ToothNumber = 30,
            ExaminedAt = start
        });

        var item = Accept(database, plan.Id, restoration, actor, start.AddMinutes(-2), 1, decay);
        Accept(database, plan.Id, followUp, actor, actualEnd, 2);
        item.TryTransition(TreatmentStatus.Scheduled, actor, start);
        item.TryTransition(TreatmentStatus.Completed, actor, actualEnd);
        database.AppointmentTreatments.Add(new AppointmentTreatment
        {
            Id = DemoSeed.DemoId(23, 1),
            AppointmentId = appointment.Id,
            TreatmentItemId = item.Id,
            AssignedAt = start,
            AssignedById = actor
        });

        var performed = new CompletedProcedure
        {
            Id = DemoSeed.DemoId(20, 1),
            PatientId = patient.Id,
            AppointmentId = appointment.Id,
            ProviderId = provider.Id,
            RecordedById = actor,
            TreatmentItemId = item.Id,
            CatalogId = restoration.Id,
            ProcedureName = item.ProcedureName,
            ProcedureCode = item.ProcedureCode,
            Fee = item.QuotedFee,
            ToothNumber = 30,
            Surfaces = decay.Surfaces,
            ChartFindingId = restored.Id,
            RequestId = DemoSeed.DemoId(22, 1),
            RequestFingerprint = "synthetic",
            CompletedAt = actualEnd
        };
        database.CompletedProcedures.Add(performed);
        if (performed.Fee > 0)
        {
            database.LedgerTransactions.AddRange(
                new LedgerTransaction
                {
                    Id = DemoSeed.DemoId(21, 1),
                    PatientId = patient.Id,
                    ProcedureId = performed.Id,
                    Type = LedgerKind.ProcedureCharge,
                    Amount = performed.Fee,
                    Description = performed.ProcedureName,
                    TransactionAt = actualEnd,
                    RecordedAt = actualEnd,
                    RecordedById = actor,
                    RequestId = DemoSeed.DemoId(22, 2),
                    RequestFingerprint = "synthetic"
                },
                new LedgerTransaction
                {
                    Id = DemoSeed.DemoId(21, 2),
                    PatientId = patient.Id,
                    Type = LedgerKind.Payment,
                    Amount = Math.Min(100m, performed.Fee),
                    Description = "Synthetic payment",
                    PaymentMethod = PaymentMethod.Cash,
                    TransactionAt = end,
                    RecordedAt = end,
                    RecordedById = DemoSeed.DemoId(1, 2),
                    RequestId = DemoSeed.DemoId(22, 3),
                    RequestFingerprint = "synthetic"
                });
        }

        var note = new VisitNote { Id = DemoSeed.DemoId(15, 1), PatientId = patient.Id, AppointmentId = appointment.Id, AuthorId = actor };
        note.Initialize(actor, actualEnd);
        note.TryEdit(new VisitNoteContent("Synthetic demonstration visit.", "Tooth #30 charted.",
            "Restoration recorded.", "Review at follow-up."), actor, actualEnd);
        note.TrySign(actor, actualEnd);
        database.VisitNotes.Add(note);
        await database.SaveChangesAsync(token);
    }

    internal static Appointment CreateVisit(PmsDbContext database, Guid patient, Guid provider, Guid operatory, Guid type,
        Guid[] resources, DateTimeOffset start, DateTimeOffset end, Guid actor, Guid? id = null)
    {
        var appointment = new Appointment
        {
            Id = id ?? DemoSeed.DemoId(14, 1),
            PatientId = patient,
            ProviderId = provider,
            OperatoryId = operatory,
            AppointmentTypeId = type,
            ScheduledStart = start,
            ScheduledEnd = end
        };
        appointment.Initialize(actor, start.AddMinutes(-4));
        database.Appointments.Add(appointment);
        database.AppointmentEvents.Add(new AppointmentStatusEvent
        {
            Id = Guid.NewGuid(),
            AppointmentId = appointment.Id,
            NewStatus = AppointmentStatus.Scheduled,
            ChangedAt = start.AddMinutes(-4),
            ChangedById = actor
        });

        (AppointmentStatus Status, DateTimeOffset At)[] steps =
        [
            (AppointmentStatus.CheckedIn, start.AddMinutes(-1)), (AppointmentStatus.InTreatment, start),
            (AppointmentStatus.Completed, end.AddMinutes(-1)), (AppointmentStatus.CheckedOut, end)
        ];
        foreach (var (status, at) in steps)
        {
            var previous = appointment.Status;
            appointment.TryTransition(status, actor, at, null);
            database.AppointmentEvents.Add(new AppointmentStatusEvent
            {
                Id = Guid.NewGuid(),
                AppointmentId = appointment.Id,
                PreviousStatus = previous,
                NewStatus = status,
                ChangedAt = at,
                ChangedById = actor
            });
        }

        database.Reservations.AddRange(resources.Select(resource => new ResourceReservation
        {
            Id = Guid.NewGuid(),
            AppointmentId = appointment.Id,
            ResourceId = resource,
            StartAt = start,
            EndAt = end
        }));
        return appointment;
    }

    private static TreatmentItem Accept(PmsDbContext database, Guid plan, ProcedureCatalogItem catalog, Guid actor,
        DateTimeOffset now, int number, ToothFinding? finding = null)
    {
        var item = new TreatmentItem
        {
            Id = DemoSeed.DemoId(17, number),
            PlanId = plan,
            CatalogId = catalog.Id,
            ProcedureName = catalog.Name,
            ProcedureCode = CdtCodes.Resolve(catalog.Code, finding?.ToothNumber, finding?.Surfaces ?? []),
            ToothNumber = finding?.ToothNumber,
            Surfaces = finding?.Surfaces ?? [],
            FindingId = finding?.Id,
            QuotedFee = catalog.Fee,
            DurationMinutes = catalog.DurationMinutes
        };
        item.Initialize(actor, now);
        item.TryTransition(TreatmentStatus.Accepted, actor, now);
        database.TreatmentItems.Add(item);
        database.TreatmentDecisions.Add(new TreatmentDecision
        {
            Id = Guid.NewGuid(),
            TreatmentItemId = item.Id,
            Decision = TreatmentStatus.Accepted,
            QuotedFee = item.QuotedFee,
            RecordedAt = now,
            RecordedById = actor
        });
        return item;
    }

    private static async Task<DateTimeOffset?> FindSlotAsync(PmsDbContext database, DateTimeOffset now,
        Guid[] resources, int duration, CancellationToken token)
    {
        var zoneName = await database.Practice.Select(item => item.Timezone).SingleAsync(token);
        var zone = TimeZoneInfo.FindSystemTimeZoneById(zoneName);
        var practiceHours = await database.PracticeHours.Select(item =>
            new WeeklyHours(item.DayOfWeek, item.LocalStart, item.LocalEnd)).ToListAsync(token);
        var providerHours = await database.ResourceAvailability.Where(item => item.ResourceId == resources[1])
            .Select(item => new WeeklyHours(item.DayOfWeek, item.LocalStart, item.LocalEnd)).ToListAsync(token);
        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        for (var offset = 0; offset < 8; offset++)
        {
            foreach (var hour in new[] { 8, 9, 10, 13, 14, 15 })
            {
                var local = day.AddDays(-offset).ToDateTime(new TimeOnly(hour, 0));
                if (zone.IsInvalidTime(local) || zone.IsAmbiguousTime(local)) continue;
                var start = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local, zone));
                var end = start.AddMinutes(duration);
                if (end >= now || !ScheduleTime.Covers(practiceHours, start, end, zone) ||
                    !ScheduleTime.Covers(providerHours, start, end, zone)) continue;

                var unavailable = await database.ResourceUnavailability.AnyAsync(item =>
                    resources.Contains(item.ResourceId) && item.StartAt < end && item.EndAt > start, token);
                var reserved = await database.Reservations.AnyAsync(item => resources.Contains(item.ResourceId) &&
                    item.ReleasedAt == null && item.StartAt < end && item.EndAt > start, token);
                if (!unavailable && !reserved) return start;
            }
        }

        return null;
    }
}
