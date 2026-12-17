using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;

namespace DentalPMS.Api.Features.Practice;

public sealed class Operatory : VersionedRecord
{
    public Guid Id { get; init; }
    public Guid ResourceId { get; init; }
    public SchedulableResource Resource { get; init; } = null!;
    public required string Name { get; set; }
    public bool Active { get; set; } = true;
}
