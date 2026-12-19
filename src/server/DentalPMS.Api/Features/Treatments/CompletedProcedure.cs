using DentalPMS.Api.Features.Clinical;

namespace DentalPMS.Api.Features.Treatments;

public sealed class CompletedProcedure
{
    public Guid Id { get; init; }
    public Guid PatientId { get; init; }
    public Guid AppointmentId { get; init; }
    public Guid ProviderId { get; init; }
    public Guid RecordedById { get; init; }
    public Guid? TreatmentItemId { get; init; }
    public Guid CatalogId { get; init; }
    public required string ProcedureName { get; init; }
    public string ProcedureCode { get; init; } = "";
    public decimal Fee { get; init; }
    public int? ToothNumber { get; init; }
    public ToothSurface[] Surfaces { get; init; } = [];
    public Guid? ChartFindingId { get; init; }
    public DateTimeOffset CompletedAt { get; init; }
    public Guid RequestId { get; init; }
    public required string RequestFingerprint { get; init; }
}
