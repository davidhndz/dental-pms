namespace DentalPMS.Api.Features.Practice;

public sealed record WeeklyHours(DayOfWeek DayOfWeek, TimeOnly LocalStart, TimeOnly LocalEnd);
public sealed record UnavailablePeriod(string StartAt, string EndAt, string Reason);
public sealed record PracticeResponse(
    string Name, string Timezone, string? Phone, string? Email, Guid Version, IReadOnlyList<WeeklyHours> Hours,
    decimal? DailyProductionGoal = null);
public sealed record PracticeRequest(
    string Name, string Timezone, string? Phone, string? Email, Guid ExpectedVersion, WeeklyHours[] Hours,
    decimal? DailyProductionGoal = null);
public sealed record ProviderResponse(Guid Id, Guid StaffId, Guid ResourceId, string DisplayName, bool Active, Guid Version);
public sealed record ProviderRequest(Guid StaffId, string DisplayName, bool Active, Guid? ExpectedVersion);
public sealed record OperatoryResponse(Guid Id, Guid ResourceId, string Name, bool Active, Guid Version);
public sealed record OperatoryRequest(string Name, bool Active, Guid? ExpectedVersion);
public sealed record AppointmentTypeResponse(Guid Id, string Name, int DefaultDurationMinutes, bool Active, Guid Version,
    string? Color = null);
public sealed record AppointmentTypeRequest(string Name, int DefaultDurationMinutes, bool Active, Guid? ExpectedVersion,
    string? Color = null);
public sealed record AvailabilityResponse(
    Guid Version, IReadOnlyList<WeeklyHours> Hours, IReadOnlyList<UnavailablePeriod> Exceptions);
public sealed record AvailabilityRequest(Guid ExpectedVersion, WeeklyHours[] Hours, UnavailablePeriod[] Exceptions);
public sealed record StaffResponse(Guid Id, string Name, string Username, string Role, bool Active, Guid Version);
public sealed record StaffRequest(string Name, string Username, string Role, bool Active, Guid? ExpectedVersion, string? Password);
