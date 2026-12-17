namespace DentalPMS.Api.Features.Scheduling;

public sealed class AppointmentStatusEvent
{
    public Guid Id { get; init; }
    public Guid AppointmentId { get; init; }
    public AppointmentStatus? PreviousStatus { get; init; }
    public AppointmentStatus NewStatus { get; init; }
    public Guid ChangedById { get; init; }
    public DateTimeOffset ChangedAt { get; init; }
}
