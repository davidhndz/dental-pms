using System.Collections.Immutable;
using System.Diagnostics;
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

    public OptimizationResult Optimize(OptimizationRequest request, CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        var busy = request.Busy.ToLookup(item => item.ResourceId)
            .ToDictionary(group => group.Key, group => group.ToList());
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
            var compared = 0;
            var exhausted = false;
            var printerWindow = false;
            var setupWindow = false;
            var unloadWindow = false;
            foreach (var printer in printers)
            {
                for (var start = RoundUp(request.From); start < request.To; start += Step)
                {
                    if (!TimeRemaining())
                    {
                        exhausted = true;
                        break;
                    }

                    var setupEnd = start.AddMinutes(job.SetupMinutes);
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
                                job.Deadline, job.SetupMinutes, job.PrintMinutes, job.UnloadMinutes, job.PostProcessMinutes, 0);
                            compared++;
                            if (best is null || Compare(candidate, best) < 0) best = candidate;
                        }

                        // A later unload cannot improve the first feasible post-processing time for this setup.
                        break;
                    }

                    if (exhausted) break;
                }

                if (exhausted) break;
            }

            if (best is null)
            {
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
        var scoreLeft = (left.LatenessMinutes, left.WaitingMinutes, left.Ready, left.PrinterId,
            left.SetupStaffId, left.UnloadStaffId, left.PostProcessStaffId, left.StationId, left.Start);
        var scoreRight = (right.LatenessMinutes, right.WaitingMinutes, right.Ready, right.PrinterId,
            right.SetupStaffId, right.UnloadStaffId, right.PostProcessStaffId, right.StationId, right.Start);
        return scoreLeft.CompareTo(scoreRight);
    }

    private static DateTimeOffset RoundUp(DateTimeOffset value)
        => new((value.UtcTicks + Step.Ticks - 1) / Step.Ticks * Step.Ticks, TimeSpan.Zero);

    private sealed record PostProcessing(PlanningResource Station, PlanningResource Staff, DateTimeOffset Start, DateTimeOffset End);
}

internal sealed record OptimizationRequest(DateTimeOffset From, DateTimeOffset To, TimeZoneInfo Zone,
    ImmutableArray<PlanningJob> Jobs, ImmutableArray<PlanningResource> Printers, ImmutableArray<PlanningResource> Staff,
    ImmutableArray<PlanningResource> Stations, ImmutableArray<PlanningInterval> Busy,
    ImmutableArray<PlanningInterval> FixedPrinterBookings);

internal sealed record PlanningResource(Guid Id, Guid ResourceId, string Name, ImmutableArray<WeeklyHours> Hours,
    ImmutableHashSet<string> Tags, ImmutableHashSet<string> SetupTags, ImmutableHashSet<string> UnloadTags,
    ImmutableHashSet<string> PostProcessTags);

internal sealed record PlanningJob(Guid Id, Guid Version, string Label, string Tag, DateTimeOffset? Deadline, bool InputReady,
    int SetupMinutes, int PrintMinutes, int UnloadMinutes, int PostProcessMinutes);

internal sealed record PlanningInterval(Guid ResourceId, DateTimeOffset Start, DateTimeOffset End);

internal sealed record OptimizationResult(ImmutableArray<RecommendedJob> Plans, ImmutableArray<UnresolvedJob> Unresolved);

internal sealed record UnresolvedJob(Guid JobId, string Label, string Reason);

internal sealed record RecommendedJob(Guid JobId, Guid Version, string Label, Guid PrinterId, string PrinterName,
    Guid SetupStaffId, string SetupStaffName, Guid UnloadStaffId, string UnloadStaffName,
    Guid PostProcessStaffId, string PostProcessStaffName, Guid StationId, string StationName,
    DateTimeOffset Start, DateTimeOffset SetupEnd, DateTimeOffset PrintEnd, DateTimeOffset UnloadStart,
    DateTimeOffset Release, DateTimeOffset PostProcessStart, DateTimeOffset Ready, DateTimeOffset? Deadline,
    int SetupMinutes, int PrintMinutes, int UnloadMinutes, int PostProcessMinutes, int ComparedCandidates)
{
    public double? SlackMinutes => (Deadline - Ready)?.TotalMinutes;
    public double LatenessMinutes => Math.Max(0, -(SlackMinutes ?? 0));
    public double WaitingMinutes => (UnloadStart - PrintEnd).TotalMinutes;
    public double OccupiedMinutes => (Release - Start).TotalMinutes;
}
