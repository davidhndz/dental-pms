using DentalPMS.Api.Features.Scheduling;

namespace DentalPMS.Api.Features.Dashboard;

public sealed record DashboardVisit(Guid Id, Guid PatientId, string PatientName, string Provider, string Operatory,
    DateTimeOffset ScheduledStart, DateTimeOffset ScheduledEnd, AppointmentStatus Status, DateTimeOffset? ActualArrival,
    DateTimeOffset? ActualStart, DateTimeOffset? ActualEnd);

public sealed record DashboardVisitList(int Count, IReadOnlyList<DashboardVisit> Items);
public sealed record FinancialDay(DateOnly Date, string Production, string Collections);
public sealed record DashboardFinancials(string Production, string Collections, string Outstanding, IReadOnlyList<FinancialDay> Trend);
