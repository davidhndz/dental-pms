using System.Globalization;
using System.Text.RegularExpressions;
using DentalPMS.Api.Features.Practice;

namespace DentalPMS.Api.Features.Scheduling;

internal static partial class ScheduleTime
{
    public static bool TryInstant(string? value, out DateTimeOffset instant)
    {
        instant = default;
        if (value is null || value.Length > 40 || !OffsetTimestamp().IsMatch(value) ||
            !DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            return false;
        }

        instant = parsed.ToUniversalTime();
        return true;
    }

    public static bool Covers(IEnumerable<WeeklyHours> hours, DateTimeOffset start, DateTimeOffset end, TimeZoneInfo zone)
    {
        var localStart = TimeZoneInfo.ConvertTime(start, zone);
        var endOffset = zone.GetUtcOffset(end.AddTicks(-1));
        if (localStart.Offset == endOffset)
        {
            return CoversLocal(hours, localStart, end.ToOffset(endOffset));
        }

        // Split at the offset change so a repeated hour cannot hide time outside configured hours.
        var earlier = start.UtcTicks;
        var later = end.UtcTicks - 1;
        while (later - earlier > 1)
        {
            var middle = earlier + (later - earlier) / 2;
            if (zone.GetUtcOffset(new DateTimeOffset(middle, TimeSpan.Zero)) == localStart.Offset)
            {
                earlier = middle;
            }
            else
            {
                later = middle;
            }
        }

        var change = new DateTimeOffset(later, TimeSpan.Zero);
        return CoversLocal(hours, localStart, change.ToOffset(localStart.Offset)) &&
            CoversLocal(hours, change.ToOffset(endOffset), end.ToOffset(endOffset));
    }

    private static bool CoversLocal(IEnumerable<WeeklyHours> hours, DateTimeOffset localStart, DateTimeOffset localEnd)
    {
        if (localStart.Date != localEnd.Date || localEnd.TimeOfDay <= localStart.TimeOfDay)
        {
            return false;
        }

        var coveredUntil = TimeOnly.FromDateTime(localStart.DateTime);
        var target = TimeOnly.FromDateTime(localEnd.DateTime);
        foreach (var interval in hours.Where(item => item.DayOfWeek == localStart.DayOfWeek).OrderBy(item => item.LocalStart))
        {
            if (interval.LocalEnd <= coveredUntil)
            {
                continue;
            }

            if (interval.LocalStart > coveredUntil)
            {
                return false;
            }

            coveredUntil = interval.LocalEnd;
            if (coveredUntil >= target)
            {
                return true;
            }
        }

        return false;
    }

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}(?::\d{2}(?:\.\d{1,7})?)?(?:Z|[+-]\d{2}:\d{2})$")]
    private static partial Regex OffsetTimestamp();
}
