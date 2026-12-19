using DentalPMS.Api.Features.Clinical;

namespace DentalPMS.Api.Features.Treatments;

public sealed record CompletePlannedRequest(Guid RequestId, Guid AppointmentId, Guid ExpectedVersion, ProcedureChartChange? ChartChange);
public sealed record CompleteUnplannedRequest(Guid RequestId, Guid CatalogId, int? ToothNumber, ToothSurface[]? Surfaces,
    ProcedureChartChange? ChartChange);
public sealed record CompletedProcedureResponse(Guid Id, string ProcedureName, int? ToothNumber, string Fee,
    Guid? TreatmentItemId, DateTimeOffset CompletedAt, Guid? ChartFindingId, Guid? ChargeId, string ProcedureCode);
public sealed record CompletionChoice(Guid Id, string ProcedureName, int? ToothNumber, ToothSurface[] Surfaces, Guid? FindingId,
    Guid Version, string QuotedFee);
