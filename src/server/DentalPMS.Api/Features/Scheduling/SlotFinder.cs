using DentalPMS.Api.Features.Practice;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Scheduling;

/// <summary>
/// Suggests the earliest bookable times. It applies the same rules as booking (practice hours, provider hours,
/// unavailable periods and reserved time) but only reads, so the booking transaction remains the final authority.
/// </summary>
internal sealed class SlotFinder(PmsDbContext database, TimeProvider clock)
{
    private const int StepMinutes = 15;

    public async Task<SlotSearchResult?> FindAsync(SlotSearch search, CancellationToken cancellationToken)
    {
        var type = await database.AppointmentTypes.AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == search.AppointmentTypeId && item.Active, cancellationToken);
        var patientResource = await database.Patients.Where(item => item.Id == search.PatientId && item.Active)
            .Select(item => (Guid?)item.ResourceId).SingleOrDefaultAsync(cancellationToken);
        if (type is null || patientResource is not Guid patient)
        {
            return null;
        }

        var duration = TimeSpan.FromMinutes(search.DurationMinutes ?? type.DefaultDurationMinutes);
        var zone = TimeZoneInfo.FindSystemTimeZoneById(
            await database.Practice.Select(item => item.Timezone).SingleAsync(cancellationToken));
        var providers = await database.Providers.AsNoTracking()
            .Where(item => item.Active && item.Staff.Active &&
                (search.ProviderId == null || item.Id == search.ProviderId))
            .OrderBy(item => item.DisplayName)
            .Select(item => new Candidate(item.Id, item.DisplayName, item.Staff.ResourceId)).ToListAsync(cancellationToken);
        var rooms = await database.Operatories.AsNoTracking()
            .Where(item => item.Active && (search.OperatoryId == null || item.Id == search.OperatoryId))
            .OrderBy(item => item.Name)
            .Select(item => new Candidate(item.Id, item.Name, item.ResourceId)).ToListAsync(cancellationToken);

        var inactive = await database.Resources.Where(item => !item.Active).Select(item => item.Id).ToListAsync(cancellationToken);
        providers.RemoveAll(item => inactive.Contains(item.ResourceId));
        rooms.RemoveAll(item => inactive.Contains(item.ResourceId));

        var now = clock.GetUtcNow();
        // The database only takes UTC times, so a local start (say, midnight Pacific) is converted first.
        var earliest = Max((search.From ?? now).ToUniversalTime(), now);
        // The loop visits Days + 1 calendar dates, so busy time must cover the last visited date in full.
        var latest = earliest.AddDays(search.Days + 1);
        var resourceIds = providers.Concat(rooms).Select(item => item.ResourceId).Append(patient).ToArray();
        var busy = await LoadBusyAsync(resourceIds, earliest, latest, cancellationToken);
        var practiceHours = await database.PracticeHours.AsNoTracking()
            .Select(item => new WeeklyHours(item.DayOfWeek, item.LocalStart, item.LocalEnd)).ToListAsync(cancellationToken);
        var providerHours = (await database.ResourceAvailability.AsNoTracking()
            .Where(item => providers.Select(provider => provider.ResourceId).Contains(item.ResourceId))
            .ToListAsync(cancellationToken))
            .GroupBy(item => item.ResourceId)
            .ToDictionary(group => group.Key,
                group => group.Select(item => new WeeklyHours(item.DayOfWeek, item.LocalStart, item.LocalEnd)).ToList());

        var slots = new List<SuggestedSlot>();
        var firstDay = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(earliest, zone).DateTime);
        for (var offset = 0; offset <= search.Days && slots.Count < search.Limit; offset++)
        {
            var date = firstDay.AddDays(offset);
            if (search.DaysOfWeek is { Count: > 0 } wanted && !wanted.Contains(date.DayOfWeek)) continue;
            var today = 0;
            // With a per-day cap, spread the day's choices out (at least an hour apart) instead of 9:00, 9:15, 9:30.
            var nextAllowed = int.MinValue;
            var spacing = search.PerDay is null ? 0 : Math.Max(60, (int)duration.TotalMinutes);
            foreach (var interval in practiceHours.Where(item => item.DayOfWeek == date.DayOfWeek).OrderBy(item => item.LocalStart))
            {
                var opening = interval.LocalStart.Hour * 60 + interval.LocalStart.Minute;
                var closing = interval.LocalEnd.Hour * 60 + interval.LocalEnd.Minute;
                if (search.LocalFrom is { } from) opening = Math.Max(opening, from.Hour * 60 + from.Minute);
                if (search.LocalTo is { } to) closing = Math.Min(closing, to.Hour * 60 + to.Minute);
                for (var minute = opening;
                    minute + duration.TotalMinutes <= closing && slots.Count < search.Limit && today < (search.PerDay ?? int.MaxValue);
                    minute += StepMinutes)
                {
                    if (minute < nextAllowed) continue;
                    var time = TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(minute));
                    var slot = TrySlot(date, time, duration, zone, earliest, practiceHours, providerHours, providers, rooms, patient, busy);
                    if (slot is not null)
                    {
                        slots.Add(slot);
                        today++;
                        nextAllowed = minute + spacing;
                    }
                }
            }
        }

        return new SlotSearchResult(slots);
    }

    private static SuggestedSlot? TrySlot(
        DateOnly date, TimeOnly time, TimeSpan duration, TimeZoneInfo zone, DateTimeOffset earliest,
        List<WeeklyHours> practiceHours, Dictionary<Guid, List<WeeklyHours>> providerHours,
        List<Candidate> providers, List<Candidate> rooms, Guid patient, List<Interval> busy)
    {
        var local = date.ToDateTime(time);
        if (zone.IsInvalidTime(local) || zone.IsAmbiguousTime(local))
        {
            return null;
        }

        var start = new DateTimeOffset(local, zone.GetUtcOffset(local));
        var end = start + duration;
        if (start < earliest || !ScheduleTime.Covers(practiceHours, start, end, zone) || IsBusy(busy, patient, start, end))
        {
            return null;
        }

        var provider = providers.FirstOrDefault(item => providerHours.TryGetValue(item.ResourceId, out var hours) &&
            ScheduleTime.Covers(hours, start, end, zone) && !IsBusy(busy, item.ResourceId, start, end));
        var room = rooms.FirstOrDefault(item => !IsBusy(busy, item.ResourceId, start, end));
        return provider is null || room is null
            ? null
            : new SuggestedSlot(start, end, provider.Id, provider.Name, room.Id, room.Name);
    }

    private async Task<List<Interval>> LoadBusyAsync(
        Guid[] resourceIds, DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken)
    {
        var reserved = await database.Reservations.AsNoTracking()
            .Where(item => resourceIds.Contains(item.ResourceId) && item.ReleasedAt == null &&
                item.StartAt < to && item.EndAt > from)
            .Select(item => new Interval(item.ResourceId, item.StartAt, item.EndAt)).ToListAsync(cancellationToken);
        var unavailable = await database.ResourceUnavailability.AsNoTracking()
            .Where(item => resourceIds.Contains(item.ResourceId) && item.StartAt < to && item.EndAt > from)
            .Select(item => new Interval(item.ResourceId, item.StartAt, item.EndAt)).ToListAsync(cancellationToken);
        return [.. reserved, .. unavailable];
    }

    private static bool IsBusy(List<Interval> busy, Guid resource, DateTimeOffset start, DateTimeOffset end)
    {
        return busy.Any(item => item.ResourceId == resource && item.Start < end && item.End > start);
    }

    private static DateTimeOffset Max(DateTimeOffset left, DateTimeOffset right) => left > right ? left : right;

    private sealed record Candidate(Guid Id, string Name, Guid ResourceId);

    private sealed record Interval(Guid ResourceId, DateTimeOffset Start, DateTimeOffset End);
}

/// <summary>
/// What to look for. DaysOfWeek (empty = any day), LocalFrom/LocalTo (practice-local time window the visit must fit in)
/// and PerDay (most results per date, so one open afternoon doesn't fill the list) narrow the search.
/// </summary>
internal sealed record SlotSearch(
    Guid PatientId, Guid AppointmentTypeId, int? DurationMinutes, Guid? ProviderId, Guid? OperatoryId,
    DateTimeOffset? From, int Days, int Limit, IReadOnlySet<DayOfWeek>? DaysOfWeek = null, TimeOnly? LocalFrom = null,
    TimeOnly? LocalTo = null, int? PerDay = null);

public sealed record SuggestedSlot(
    DateTimeOffset Start, DateTimeOffset End, Guid ProviderId, string ProviderName, Guid OperatoryId, string OperatoryName);

public sealed record SlotSearchResult(IReadOnlyList<SuggestedSlot> Slots);

public sealed record OpenDay(DateOnly Date, int Openings);

public sealed record OpenDaysResult(IReadOnlyList<OpenDay> Days);
