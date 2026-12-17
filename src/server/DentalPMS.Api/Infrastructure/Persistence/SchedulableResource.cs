namespace DentalPMS.Api.Infrastructure.Persistence;

public sealed class SchedulableResource
{
    public Guid Id { get; init; }
    public required string Type { get; init; }
    public bool Active { get; init; } = true;
}
