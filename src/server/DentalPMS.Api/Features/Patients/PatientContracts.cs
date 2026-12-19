namespace DentalPMS.Api.Features.Patients;

public sealed record PatientSummary(
    Guid Id, string PatientNumber, string FirstName, string LastName, DateOnly BirthDate,
    string? Phone, string? PrimaryProviderName, bool Active);

public sealed record PatientResponse(
    Guid Id, string PatientNumber, string FirstName, string LastName, DateOnly BirthDate, string? Phone,
    string? Email, string? ResponsibleParty, Guid? PrimaryProviderId, string? PrimaryProviderName,
    string? InsuranceCarrier, string? InsuranceMemberReference, bool Active, Guid Version, Guid? FeeScheduleId = null);

public sealed record PatientRequest(
    string FirstName, string LastName, DateOnly BirthDate, string? Phone, string? Email, string? ResponsibleParty,
    Guid? PrimaryProviderId, string? InsuranceCarrier, string? InsuranceMemberReference, Guid? ExpectedVersion);

public sealed record PatientSearchResponse(IReadOnlyList<PatientSummary> Items, int Page, int PageSize, int Total);
public sealed record PatientDeactivateRequest(Guid ExpectedVersion);
public sealed record MedicalHistoryRequest(MedicalHistoryType Type, string Text, bool Active, bool Reviewed);
public sealed record MedicalHistoryItem(
    Guid Id, MedicalHistoryType Type, string Text, bool Active, string AuthorName, DateTimeOffset RecordedAt,
    Guid? SupersedesId, bool Reviewed, bool CanEdit);
public sealed record MedicalAlert(Guid Id, string Text);
public sealed record MedicalHistoryResponse(
    IReadOnlyList<MedicalHistoryItem> Entries, IReadOnlyList<MedicalAlert> ActiveAlerts, int ActiveAlertCount, bool CanManageClinicalAlerts,
    bool CanViewHistory, int Page, bool HasMore);
