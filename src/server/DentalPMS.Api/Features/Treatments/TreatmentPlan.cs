using DentalPMS.Api.Shared;

namespace DentalPMS.Api.Features.Treatments;

public sealed class TreatmentPlan : VersionedRecord
{
    public Guid Id { get; init; }
    public Guid PatientId { get; init; }
    public Guid ProviderId { get; init; }
    public required string Name { get; init; }
}
