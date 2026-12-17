namespace DentalPMS.Api.Features.Scheduling;

public sealed class ResourceAvailability
{
    public Guid Id { get; init; }
    public Guid ResourceId { get; init; }
    public DayOfWeek DayOfWeek { get; init; }
    public TimeOnly LocalStart { get; init; }
    public TimeOnly LocalEnd { get; init; }
}
