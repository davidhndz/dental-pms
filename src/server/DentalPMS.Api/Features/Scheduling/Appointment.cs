using DentalPMS.Api.Shared;

namespace DentalPMS.Api.Features.Scheduling;

public sealed class Appointment : VersionedRecord
{
    public Guid Id { get; init; }
    public Guid PatientId { get; set; }
    public Guid ProviderId { get; set; }
    public Guid OperatoryId { get; set; }
    public Guid AppointmentTypeId { get; set; }
    public DateTimeOffset ScheduledStart { get; set; }
    public DateTimeOffset ScheduledEnd { get; set; }
    public AppointmentStatus Status { get; private set; } = AppointmentStatus.Scheduled;
    public DateTimeOffset? ActualArrival { get; private set; }
    public DateTimeOffset? ActualStart { get; private set; }
    public DateTimeOffset? ActualEnd { get; private set; }
    public DateTimeOffset? ActualCheckout { get; private set; }
    public string? CancellationReason { get; private set; }
    /// <summary>A doctor who drops into this visit (usually a hygiene visit) for an exam, and when.</summary>
    public Guid? ExamProviderId { get; set; }
    public DateTimeOffset? ExamStart { get; set; }
    public DateTimeOffset? ExamEnd { get; set; }

    /// <summary>When the patient confirmed this visit, and how ("Text reply", "Phone"). Cleared when the time changes.</summary>
    public DateTimeOffset? ConfirmedAt { get; set; }
    public string? ConfirmedVia { get; set; }

    public bool TryTransition(AppointmentStatus next, Guid actorId, DateTimeOffset now, string? reason)
    {
        var allowed = (Status, next) switch
        {
            (AppointmentStatus.Scheduled, AppointmentStatus.CheckedIn or AppointmentStatus.Cancelled or AppointmentStatus.NoShow) => true,
            (AppointmentStatus.CheckedIn, AppointmentStatus.InTreatment or AppointmentStatus.Cancelled) => true,
            (AppointmentStatus.InTreatment, AppointmentStatus.Completed) => true,
            (AppointmentStatus.Completed, AppointmentStatus.CheckedOut) => true,
            _ => false
        };

        if (!allowed)
        {
            return false;
        }

        switch (next)
        {
            case AppointmentStatus.CheckedIn:
                ActualArrival = now;
                break;
            case AppointmentStatus.InTreatment:
                ActualStart = now;
                break;
            case AppointmentStatus.Completed:
                ActualEnd = now;
                break;
            case AppointmentStatus.CheckedOut:
                ActualCheckout = now;
                break;
            case AppointmentStatus.Cancelled:
                CancellationReason = reason;
                break;
        }

        Status = next;
        MarkChanged(actorId, now);
        return true;
    }
}
