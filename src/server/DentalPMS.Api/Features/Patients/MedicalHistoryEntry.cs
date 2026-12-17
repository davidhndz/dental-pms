using DentalPMS.Api.Features.Auth;

namespace DentalPMS.Api.Features.Patients;

public sealed class MedicalHistoryEntry
{
    public Guid Id { get; init; }
    public Guid PatientId { get; init; }
    public MedicalHistoryType Type { get; init; }
    public required string Text { get; init; }
    public bool Active { get; init; }
    public Guid AuthorId { get; init; }
    public StaffMember Author { get; init; } = null!;
    public DateTimeOffset RecordedAt { get; init; }
    public Guid? SupersedesId { get; init; }
    public Guid? ReviewedById { get; init; }
}

public enum MedicalHistoryType
{
    Condition,
    Allergy,
    Medication,
    Alert
}
