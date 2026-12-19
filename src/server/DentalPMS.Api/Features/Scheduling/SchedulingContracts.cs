using DentalPMS.Api.Features.Practice;

namespace DentalPMS.Api.Features.Scheduling;

public sealed record AppointmentRequest(
    Guid PatientId, Guid ProviderId, Guid OperatoryId, Guid AppointmentTypeId, string ScheduledStart,
    int? DurationMinutes, Guid? ExpectedVersion, Guid[]? TreatmentItemIds, Guid? ExamProviderId = null,
    int? ExamOffsetMinutes = null, int? ExamMinutes = null);

public sealed record VisitActionRequest(Guid ExpectedVersion, string? Reason);

public sealed record AppointmentResponse(
    Guid Id, Guid PatientId, string PatientName, Guid ProviderId, string ProviderName, Guid OperatoryId,
    string OperatoryName, Guid AppointmentTypeId, string AppointmentTypeName, DateTimeOffset ScheduledStart,
    DateTimeOffset ScheduledEnd, AppointmentStatus Status, DateTimeOffset? ActualArrival, DateTimeOffset? ActualStart,
    DateTimeOffset? ActualEnd, DateTimeOffset? ActualCheckout, string? CancellationReason, Guid Version,
    IReadOnlyList<AppointmentTreatmentResponse> Treatments, ExamBlock? Exam = null, DateTimeOffset? ConfirmedAt = null,
    string? ConfirmedVia = null, AppointmentFlags? Flags = null, decimal Production = 0);

/// <summary>
/// What the front desk should notice on the calendar card. NewPatient marks the patient's first appointment (no earlier
/// visit that was kept or still booked). Alerts count medical alerts and allergies.
/// </summary>
public sealed record AppointmentFlags(bool NewPatient, int Alerts, bool Owes, bool InsuranceProblem, bool IntakeWaiting);

public sealed record ExamBlock(Guid ProviderId, string ProviderName, DateTimeOffset Start, DateTimeOffset End);

public sealed record AppointmentTreatmentResponse(Guid Id, string ProcedureName, int DurationMinutes, bool Active);

public sealed record ScheduleOption(Guid Id, string Name);
public sealed record ProviderOption(Guid Id, string Name, IReadOnlyList<WeeklyHours> Hours);
public sealed record AppointmentTypeOption(Guid Id, string Name, int DefaultDurationMinutes, string? Color = null);
public sealed record ScheduleOptions(
    string Timezone, DateOnly Today, IReadOnlyList<WeeklyHours> PracticeHours, IReadOnlyList<ProviderOption> Providers,
    IReadOnlyList<ScheduleOption> Operatories, IReadOnlyList<AppointmentTypeOption> AppointmentTypes,
    Guid? ClinicalProviderId, decimal? DailyProductionGoal = null);
