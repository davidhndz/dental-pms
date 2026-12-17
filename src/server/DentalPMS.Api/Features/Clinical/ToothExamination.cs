namespace DentalPMS.Api.Features.Clinical;

public sealed class ToothExamination
{
    public Guid Id { get; init; }
    public Guid PatientId { get; init; }
    public int ToothNumber { get; init; }
    public Guid ProviderId { get; init; }
    public DateTimeOffset ExaminedAt { get; init; }
}
