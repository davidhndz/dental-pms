using System.Globalization;
using System.Text.RegularExpressions;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Shared;

namespace DentalPMS.Api.Features.Practice;

internal static partial class HoursValidation
{
    public static bool ValidWeeklyHours(WeeklyHours[]? hours)
    {
        if (hours is null || hours.Length > 56 ||
            hours.Any(period => period is null || !Enum.IsDefined(period.DayOfWeek) || period.LocalEnd <= period.LocalStart))
        {
            return false;
        }

        foreach (var day in hours.GroupBy(period => period.DayOfWeek))
        {
            TimeOnly? previousEnd = null;
            foreach (var period in day.OrderBy(period => period.LocalStart))
            {
                if (previousEnd > period.LocalStart)
                {
                    return false;
                }

                previousEnd = period.LocalEnd;
            }
        }

        return true;
    }

    public static List<ResourceUnavailability>? ParseExceptions(Guid resourceId, UnavailablePeriod[]? periods)
    {
        if (periods is null || periods.Length > 100)
        {
            return null;
        }

        var parsed = new List<ResourceUnavailability>();
        foreach (var period in periods)
        {
            if (period is null || !TryInstant(period.StartAt, out var start) || !TryInstant(period.EndAt, out var end) ||
                end <= start || !FieldValues.Required(period.Reason, 200))
            {
                return null;
            }

            parsed.Add(new ResourceUnavailability
            {
                Id = Guid.NewGuid(),
                ResourceId = resourceId,
                StartAt = start,
                EndAt = end,
                Reason = period.Reason.Trim()
            });
        }

        return parsed;
    }

    private static bool TryInstant(string? value, out DateTimeOffset instant)
    {
        instant = default;
        if (value is null || !OffsetSuffix().IsMatch(value) ||
            !DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            return false;
        }

        instant = parsed.ToUniversalTime();
        return true;
    }

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}(?::\d{2}(?:\.\d{1,7})?)?(?:Z|[+-]\d{2}:\d{2})$")]
    private static partial Regex OffsetSuffix();
}
