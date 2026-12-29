using System.Collections.Immutable;
using System.Diagnostics;
using DentalPMS.Api.Features.Manufacturing;
using DentalPMS.Api.Features.Practice;
using DentalPMS.Api.Features.Scheduling;

namespace DentalPMS.Api.Features.Optimization;

internal interface IScheduleOptimizer
{
    OptimizationResult Optimize(OptimizationRequest request, CancellationToken cancellationToken);
}

internal sealed class ScheduleOptimizer : IScheduleOptimizer
{
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan Step = TimeSpan.FromMinutes(5);

    /// <summary>Extra setup time when a printer must change or top up its resin before the job.</summary>
    public const int ResinSwapMinutes = 15;

    public OptimizationResult Optimize(OptimizationRequest request, CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        var busy = request.Busy.ToLookup(item => item.ResourceId)
            .ToDictionary(group => group.Key, group => group.ToList());
        // What each printer holds, and what is on the shelf, as the plan uses it up job by job.
        var tanks = request.Printers.Where(item => item.Resin is not null)
            .ToDictionary(item => item.Id, item => new Tank(item.Resin!.Tag, item.Resin.TankMl, item.Resin.CapacityMl, item.Resin.ExpiresOn));
        var shelf = (request.Shelf ?? ImmutableDictionary<string, decimal>.Empty).ToDictionary(item => item.Key, item => item.Value);
        var plans = ImmutableArray.CreateBuilder<RecommendedJob>();
        var unresolved = ImmutableArray.CreateBuilder<UnresolvedJob>();
        var valid = request.Jobs.OrderBy(job => job.Deadline ?? DateTimeOffset.MaxValue).ThenBy(job => job.Id);
        bool TimeRemaining()
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Stopwatch.GetElapsedTime(started) < Budget;
        }

        foreach (var job in valid)
        {
            if (!TimeRemaining())
            {
                unresolved.Add(new(job.Id, job.Label, "Search budget expired. Regenerate after narrowing the queue."));
                continue;
            }

            if (!job.InputReady)
            {
                unresolved.Add(new(job.Id, job.Label, "Confirm approved fabrication input."));
                continue;
            }

            var printers = request.Printers.Where(item => item.Tags.Contains(job.Tag)).OrderBy(item => item.Id).ToArray();
            var staff = request.Staff.OrderBy(item => item.Id).ToArray();
            var setup = staff.Where(item => item.SetupTags.Contains(job.Tag)).ToArray();
            var unload = staff.Where(item => item.UnloadTags.Contains(job.Tag)).ToArray();
            var post = staff.Where(item => item.PostProcessTags.Contains(job.Tag)).ToArray();
            var stations = request.Stations.OrderBy(item => item.Id).ToArray();
            var missing = MissingResources(printers, setup, unload, post, stations);
            if (missing is not null)
            {
                unresolved.Add(new(job.Id, job.Label, missing));
                continue;
            }

            RecommendedJob? best = null;
            var resinBlocked = 0;
            var compared = 0;
            var exhausted = false;
            var printerWindow = false;
            var setupWindow = false;
            var unloadWindow = false;
            foreach (var printer in printers)
            {
                var blockedHere = false;
                for (var start = RoundUp(request.From); start < request.To; start += Step)
                {
                    if (!TimeRemaining())
                    {
                        exhausted = true;
                        break;
                    }

                    var (resinOk, swap) = Resin(printer, job, start.AddMinutes(job.SetupMinutes + job.PrintMinutes));
                    if (!resinOk)
                    {
                        blockedHere = true;
                        break;
                    }

                    var setupMinutes = job.SetupMinutes + (swap ? ResinSwapMinutes : 0);
                    var setupEnd = start.AddMinutes(setupMinutes);
                    var printEnd = setupEnd.AddMinutes(job.PrintMinutes);
                    var earliestRelease = printEnd.AddMinutes(job.UnloadMinutes);
                    if (earliestRelease >= request.To || !Free(printer, start, earliestRelease)) continue;
                    printerWindow = true;
                    var setupOperator = setup.FirstOrDefault(item => Free(item, start, setupEnd));
                    if (setupOperator is null) continue;
                    setupWindow = true;

                    for (var unloadStart = printEnd; unloadStart < request.To; unloadStart += Step)
                    {
                        if (!TimeRemaining())
                        {
                            exhausted = true;
                            break;
                        }

                        var release = unloadStart.AddMinutes(job.UnloadMinutes);
                        if (release >= request.To || !Free(printer, start, release)) break;
                        var unloadOperator = unload.FirstOrDefault(item => Free(item, unloadStart, release));
                        if (unloadOperator is null) continue;
                        unloadWindow = true;

                        var finish = FindPostProcessing(release);
                        if (finish is not null)
                        {
                            var candidate = new RecommendedJob(job.Id, job.Version, job.Label, printer.Id, printer.Name,
                                setupOperator.Id, setupOperator.Name, unloadOperator.Id, unloadOperator.Name,
                                finish.Staff.Id, finish.Staff.Name, finish.Station.Id, finish.Station.Name,
                                start, setupEnd, printEnd, unloadStart, release, finish.Start, finish.End,
                                job.Deadline, setupMinutes, job.PrintMinutes, job.UnloadMinutes, job.PostProcessMinutes, 0, swap);
                            compared++;
                            if (best is null || Compare(candidate, best) < 0) best = candidate;
                        }

                        // A later unload cannot improve the first feasible post-processing time for this setup.
                        break;
                    }

                    if (exhausted) break;
                }

                if (blockedHere) resinBlocked++;
                if (exhausted) break;
            }

            if (best is null)
            {
                if (!exhausted && resinBlocked == printers.Length)
                {
                    unresolved.Add(new(job.Id, job.Label,
                        $"Not enough {job.ResinName ?? "resin"} on any compatible printer or on the shelf. Refill or restock."));
                    continue;
                }

                var reason = (exhausted, printerWindow, setupWindow, unloadWindow) switch
                {
                    (true, _, _, _) => "Search budget expired before finding a feasible plan.",
                    (_, false, _, _) => "No continuous printer window. Review operating hours, reservations, or physical release.",
                    (_, _, false, _) => "No qualified setup operator is available during a printer window.",
                    (_, _, _, false) => "No qualified unload operator is available before the printer window ends.",
                    _ => "No shared finishing station and qualified post-processing staff window after unload."
                };
                unresolved.Add(new(job.Id, job.Label, reason));
                continue;
            }

            plans.Add(best with { ComparedCandidates = compared });
            UseResin(best.PrinterId, job, best.ResinSwap);
            AddBusy(printers.Single(item => item.Id == best.PrinterId), best.Start, best.Release);
            AddBusy(setup.Single(item => item.Id == best.SetupStaffId), best.Start, best.SetupEnd);
            AddBusy(unload.Single(item => item.Id == best.UnloadStaffId), best.UnloadStart, best.Release);
            AddBusy(post.Single(item => item.Id == best.PostProcessStaffId), best.PostProcessStart, best.Ready);
            AddBusy(stations.Single(item => item.Id == best.StationId), best.PostProcessStart, best.Ready);

            PostProcessing? FindPostProcessing(DateTimeOffset earliest)
            {
                for (var start = earliest; start < request.To; start += Step)
                {
                    if (!TimeRemaining()) return null;
                    var end = start.AddMinutes(job.PostProcessMinutes);
                    if (end > request.To) return null;
                    var station = stations.FirstOrDefault(item => Free(item, start, end));
                    if (station is null) continue;

                    var operatorForFinish = post.FirstOrDefault(item => Free(item, start, end));
                    if (operatorForFinish is not null) return new(station, operatorForFinish, start, end);
                }

                return null;
            }
        }

        return new(plans.ToImmutable(), unresolved.ToImmutable());

        // A printer can take a job when its tank covers it and the resin is in date. If not, a refill or swap from
        // the shelf can fix that, at the cost of extra setup time, as long as the shelf has enough.
        (bool Ok, bool Swap) Resin(PlanningResource printer, PlanningJob job, DateTimeOffset printEnd)
        {
            if (job.ResinMl <= 0 || !tanks.TryGetValue(printer.Id, out var tank)) return (true, false);
            var expired = tank.Expires is DateOnly date && date < DateOnly.FromDateTime(printEnd.UtcDateTime);
            if (tank.Tag == job.Tag && tank.Ml >= job.ResinMl && !expired) return (true, false);
            return shelf.GetValueOrDefault(job.Tag) >= job.ResinMl ? (true, true) : (false, false);
        }

        void UseResin(Guid printerId, PlanningJob job, bool swap)
        {
            if (job.ResinMl <= 0 || !tanks.TryGetValue(printerId, out var tank)) return;
            if (swap)
            {
                // Top up (same resin) or switch (different resin) from the shelf, up to what the tank holds.
                var onShelf = shelf.GetValueOrDefault(job.Tag);
                var keep = tank.Tag == job.Tag ? tank.Ml : 0;
                var filled = Math.Min(tank.Capacity, keep + onShelf);
                shelf[job.Tag] = Math.Max(0, onShelf - (filled - keep));
                tank.Tag = job.Tag;
                tank.Ml = filled;
                tank.Expires = null;
            }

            tank.Ml -= job.ResinMl;
        }

        bool Free(PlanningResource resource, DateTimeOffset from, DateTimeOffset to) =>
            ScheduleTime.Covers(resource.Hours, from, to, request.Zone) &&
            (!busy.TryGetValue(resource.ResourceId, out var existing) ||
                !existing.Any(item => item.Start < to && item.End > from));

        void AddBusy(PlanningResource resource, DateTimeOffset from, DateTimeOffset to)
        {
            if (!busy.TryGetValue(resource.ResourceId, out var existing))
                busy[resource.ResourceId] = existing = [];
            existing.Add(new(resource.ResourceId, from, to));
        }
    }

    private static string? MissingResources(PlanningResource[] printers, PlanningResource[] setup,
        PlanningResource[] unload, PlanningResource[] post, PlanningResource[] stations)
    {
        if (printers.Length == 0) return "No compatible active printer. Review printer compatibility.";
        if (setup.Length == 0 || unload.Length == 0 || post.Length == 0)
            return "At least one task has no qualified staff member. Review staff qualifications.";
        if (stations.Length == 0) return "No active finishing station.";
        return null;
    }

    private static int Compare(RecommendedJob left, RecommendedJob right)
    {
        var scoreLeft = (left.LatenessMinutes, left.ResinSwap, left.WaitingMinutes, left.Ready, left.PrinterId,
            left.SetupStaffId, left.UnloadStaffId, left.PostProcessStaffId, left.StationId, left.Start);
        var scoreRight = (right.LatenessMinutes, right.ResinSwap, right.WaitingMinutes, right.Ready, right.PrinterId,
            right.SetupStaffId, right.UnloadStaffId, right.PostProcessStaffId, right.StationId, right.Start);
        return scoreLeft.CompareTo(scoreRight);
    }

    private static DateTimeOffset RoundUp(DateTimeOffset value)
        => new((value.UtcTicks + Step.Ticks - 1) / Step.Ticks * Step.Ticks, TimeSpan.Zero);

    private sealed class Tank(string? tag, decimal ml, decimal capacity, DateOnly? expires)
    {
        public string? Tag { get; set; } = tag;
        public decimal Ml { get; set; } = ml;
        public decimal Capacity { get; } = capacity;
        public DateOnly? Expires { get; set; } = expires;
    }

    private sealed record PostProcessing(PlanningResource Station, PlanningResource Staff, DateTimeOffset Start, DateTimeOffset End);
}

internal sealed record OptimizationRequest(DateTimeOffset From, DateTimeOffset To, TimeZoneInfo Zone,
    ImmutableArray<PlanningJob> Jobs, ImmutableArray<PlanningResource> Printers, ImmutableArray<PlanningResource> Staff,
    ImmutableArray<PlanningResource> Stations, ImmutableArray<PlanningInterval> Busy,
    ImmutableArray<PlanningInterval> FixedPrinterBookings, ImmutableDictionary<string, decimal>? Shelf = null);

internal sealed record PlanningResource(Guid Id, Guid ResourceId, string Name, ImmutableArray<WeeklyHours> Hours,
    ImmutableHashSet<string> Tags, ImmutableHashSet<string> SetupTags, ImmutableHashSet<string> UnloadTags,
    ImmutableHashSet<string> PostProcessTags, PrinterResin? Resin = null);

/// <summary>What a printer holds: the resin tag loaded, how much is in the tank, and when that bottle expires.</summary>
internal sealed record PrinterResin(string? Tag, decimal TankMl, decimal CapacityMl, DateOnly? ExpiresOn);

internal sealed record PlanningJob(Guid Id, Guid Version, string Label, string Tag, DateTimeOffset? Deadline, bool InputReady,
    int SetupMinutes, int PrintMinutes, int UnloadMinutes, int PostProcessMinutes, decimal ResinMl = 0, string? ResinName = null);

internal sealed record PlanningInterval(Guid ResourceId, DateTimeOffset Start, DateTimeOffset End);

internal sealed record OptimizationResult(ImmutableArray<RecommendedJob> Plans, ImmutableArray<UnresolvedJob> Unresolved);

internal sealed record UnresolvedJob(Guid JobId, string Label, string Reason);

internal sealed record RecommendedJob(Guid JobId, Guid Version, string Label, Guid PrinterId, string PrinterName,
    Guid SetupStaffId, string SetupStaffName, Guid UnloadStaffId, string UnloadStaffName,
    Guid PostProcessStaffId, string PostProcessStaffName, Guid StationId, string StationName,
    DateTimeOffset Start, DateTimeOffset SetupEnd, DateTimeOffset PrintEnd, DateTimeOffset UnloadStart,
    DateTimeOffset Release, DateTimeOffset PostProcessStart, DateTimeOffset Ready, DateTimeOffset? Deadline,
    int SetupMinutes, int PrintMinutes, int UnloadMinutes, int PostProcessMinutes, int ComparedCandidates, bool ResinSwap = false)
{
    public double? SlackMinutes => (Deadline - Ready)?.TotalMinutes;
    public double LatenessMinutes => Math.Max(0, -(SlackMinutes ?? 0));
    public double WaitingMinutes => (UnloadStart - PrintEnd).TotalMinutes;
    public double OccupiedMinutes => (Release - Start).TotalMinutes;

    /// <summary>The durations to book, keeping apart the setup time that is only there for a resin swap.</summary>
    public JobEstimates ToEstimates() => new(SetupMinutes, PrintMinutes, UnloadMinutes, PostProcessMinutes)
    {
        ResinSwap = ResinSwap ? ScheduleOptimizer.ResinSwapMinutes : 0
    };
}
