namespace DentalPMS.Api.Features.Scheduling;

public sealed class ResourceUnavailability
{
    public Guid Id { get; init; }
    public Guid ResourceId { get; init; }
    public DateTimeOffset StartAt { get; init; }
    public DateTimeOffset EndAt { get; init; }
    public required string Reason { get; init; }
}
