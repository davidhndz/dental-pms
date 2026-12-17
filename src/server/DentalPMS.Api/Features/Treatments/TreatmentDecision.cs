namespace DentalPMS.Api.Features.Treatments;

public sealed class TreatmentDecision
{
    public Guid Id { get; init; }
    public Guid TreatmentItemId { get; init; }
    public TreatmentStatus Decision { get; init; }
    public Guid RecordedById { get; init; }
    public DateTimeOffset RecordedAt { get; init; }
    public decimal QuotedFee { get; init; }
}
