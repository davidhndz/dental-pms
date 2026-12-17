namespace DentalPMS.Api.Features.Treatments;

public sealed class AppointmentTreatment
{
    public Guid Id { get; init; }
    public Guid AppointmentId { get; init; }
    public Guid TreatmentItemId { get; init; }
    public TreatmentItem Item { get; init; } = null!;
    public Guid AssignedById { get; init; }
    public DateTimeOffset AssignedAt { get; init; }
    public DateTimeOffset? ReleasedAt { get; private set; }
    public Guid? ReleasedById { get; private set; }

    public void Release(Guid actor, DateTimeOffset now)
    {
        ReleasedAt = now;
        ReleasedById = actor;
    }
}
