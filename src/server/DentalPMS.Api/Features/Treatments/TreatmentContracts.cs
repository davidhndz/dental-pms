using DentalPMS.Api.Features.Clinical;

namespace DentalPMS.Api.Features.Treatments;

public sealed record TreatmentPlanRequest(Guid PatientId, string Name);
public sealed record TreatmentItemRequest(Guid CatalogId, int? ToothNumber, ToothSurface[]? Surfaces, Guid? FindingId);
public sealed record TreatmentDecisionRequest(Guid ExpectedVersion);
public sealed record TreatmentPlanResponse(Guid Id, string Name, IReadOnlyList<TreatmentItemResponse> Items);
public sealed record TreatmentItemResponse(Guid Id, string ProcedureName, int DurationMinutes, TreatmentStatus Status,
    Guid Version, int? ToothNumber, ToothSurface[] Surfaces, Guid? FindingId, string? QuotedFee, Guid? AppointmentId,
    Guid CatalogId, string ProcedureCode);
public sealed record TreatmentWorklistItem(Guid Id, Guid PatientId, string PatientName, string ProcedureName, int DurationMinutes);
public sealed record TreatmentCatalogOption(Guid Id, string Code, string Name, string Fee, int DurationMinutes,
    bool RequiresTooth, bool RequiresSurface, string OfficeFee);
