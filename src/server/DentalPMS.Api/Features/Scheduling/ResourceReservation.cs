namespace DentalPMS.Api.Features.Scheduling;

public sealed class ResourceReservation
{
    public Guid Id { get; init; }
    public Guid ResourceId { get; init; }
    public Guid? AppointmentId { get; init; }
    public Guid? PrintJobId { get; init; }
    public Guid? ProductionTaskId { get; init; }
    public DateTimeOffset StartAt { get; init; }
    public DateTimeOffset EndAt { get; init; }
    public DateTimeOffset? ReleasedAt { get; private set; }

    public void Release(DateTimeOffset now)
    {
        ReleasedAt ??= now;
    }
}
