using DentalPMS.Api.Features.Practice;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;

namespace DentalPMS.Api.Features.Patients;

public sealed class Patient : VersionedRecord
{
    public Guid Id { get; init; }
    public Guid ResourceId { get; init; }
    public SchedulableResource Resource { get; init; } = null!;
    public required string PatientNumber { get; init; }
    public required string FirstName { get; set; }
    public required string LastName { get; set; }
    public required string SearchName { get; set; }
    public DateOnly BirthDate { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? ResponsibleParty { get; set; }
    public Guid? PrimaryProviderId { get; set; }
    public Provider? PrimaryProvider { get; init; }
    public string? InsuranceCarrier { get; set; }
    public string? InsuranceMemberReference { get; set; }
    /// <summary>The fee schedule this patient is charged from, or null for the office fees.</summary>
    public Guid? FeeScheduleId { get; set; }
    /// <summary>The family member who receives the statement and pays, or null when the patient is their own guarantor.</summary>
    public Guid? GuarantorId { get; set; }
    public bool Active { get; private set; } = true;

    public void Deactivate()
    {
        Active = false;
        Resource.Active = false;
    }
}
