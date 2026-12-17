using DentalPMS.Api.Shared;

namespace DentalPMS.Api.Features.Treatments;

public sealed class ProcedureCatalogItem : VersionedRecord
{
    public Guid Id { get; init; }
    public required string Code { get; set; }
    public required string Name { get; set; }
    public decimal Fee { get; set; }
    public int DurationMinutes { get; set; }
    public bool RequiresTooth { get; set; }
    public bool RequiresSurface { get; set; }
    public bool Active { get; set; } = true;
}
