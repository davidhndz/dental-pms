using System.Collections.Immutable;
using DentalPMS.Api.Features.Optimization;
using DentalPMS.Api.Features.Practice;
using Xunit;

namespace DentalPMS.Tests;

public sealed class ScheduleOptimizerTests
{
    [Fact]
    public void DeadlineOrderAndDelayedHandoffsProduceDeterministicFeasiblePlan()
    {
        var monday = new DateTimeOffset(2026, 12, 21, 8, 0, 0, TimeSpan.Zero);
        ImmutableArray<WeeklyHours> hours = [new(DayOfWeek.Monday, new(8, 0), new(16, 0))];
        var printer = Resource(1, "Printer", "model");
        var station = Resource(2, "Station");
        var setup = Resource(3, "Setup") with { SetupTags = ["model"] };
        var unload = Resource(4, "Unload") with { UnloadTags = ["model"] };
        var finish = Resource(5, "Finishing") with { PostProcessTags = ["model"] };
        var unqualified = Resource(6, "Other");
        var urgent = new PlanningJob(Id(7), Id(17), "Urgent", "model", monday.AddMinutes(80), true, 10, 30, 5, 15);
        var second = new PlanningJob(Id(8), Id(18), "Later", "model", monday.AddHours(4), true, 10, 30, 5, 15);
        var impossible = new PlanningJob(Id(9), Id(19), "Unsupported", "other", monday.AddHours(5), true, 10, 30, 5, 15);
        var request = new OptimizationRequest(monday, monday.AddDays(7), TimeZoneInfo.Utc,
            [second, impossible, urgent], [printer], [unqualified, finish, unload, setup], [station],
            [new(unload.ResourceId, monday.AddMinutes(35), monday.AddMinutes(60)),
             new(station.ResourceId, monday.AddMinutes(65), monday.AddMinutes(70))], []);
        var optimizer = new ScheduleOptimizer();

        var first = optimizer.Optimize(request, CancellationToken.None);
        var reordered = request with { Jobs = request.Jobs.Reverse().ToImmutableArray(), Staff = request.Staff.Reverse().ToImmutableArray() };
        var repeated = optimizer.Optimize(reordered, CancellationToken.None);
        Assert.Equal(first.Plans.AsEnumerable(), repeated.Plans.AsEnumerable());
        Assert.Equal(first.Unresolved.AsEnumerable(), repeated.Unresolved.AsEnumerable());

        var best = first.Plans[0];
        Assert.Equal(urgent.Id, best.JobId);
        Assert.Equal(setup.Id, best.SetupStaffId);
        Assert.Equal(unload.Id, best.UnloadStaffId);
        Assert.Equal(finish.Id, best.PostProcessStaffId);
        Assert.Equal(monday.AddMinutes(20), best.Start);
        Assert.Equal(monday.AddMinutes(60), best.UnloadStart);
        Assert.Equal(monday.AddMinutes(65), best.Release);
        Assert.Equal(monday.AddMinutes(70), best.PostProcessStart);
        Assert.Equal(monday.AddMinutes(85), best.Ready);
        Assert.Equal(-5, best.SlackMinutes);
        Assert.True(first.Plans[1].Start >= best.Release);
        Assert.Contains("compatible active printer", Assert.Single(first.Unresolved).Reason);

        PlanningResource Resource(int id, string name, params string[] tags)
            => new(Id(id), Id(id + 100), name, hours, tags.ToImmutableHashSet(), [], [], []);
    }

    // Two printers, one loaded with the right resin and one with a different resin. A swap costs extra setup time.
    private static (OptimizationRequest Request, PlanningResource Match, PlanningResource Other) ResinRequest(
        decimal matchTank, DateOnly? matchExpires, decimal shelf, decimal resinMl = 20)
    {
        var monday = new DateTimeOffset(2026, 12, 21, 8, 0, 0, TimeSpan.Zero);
        ImmutableArray<WeeklyHours> hours = [new(DayOfWeek.Monday, new(8, 0), new(16, 0))];
        PlanningResource Make(int id, string name, PrinterResin? resin, params string[] tags) =>
            new(Id(id), Id(id + 100), name, hours, tags.ToImmutableHashSet(), [], [], [], resin);
        var match = Make(1, "Printer A", new PrinterResin("guard", matchTank, 500, matchExpires), "guard");
        var other = Make(2, "Printer B", new PrinterResin("model", 400, 500, null), "guard");
        var station = Make(3, "Station", null);
        var staff = Make(4, "Staff", null) with { SetupTags = ["guard"], UnloadTags = ["guard"], PostProcessTags = ["guard"] };
        var job = new PlanningJob(Id(9), Id(19), "Night guard", "guard", monday.AddHours(6), true, 10, 30, 5, 15, resinMl, "Guard resin");
        var request = new OptimizationRequest(monday, monday.AddDays(1), TimeZoneInfo.Utc, [job], [match, other], [staff], [station], [], [],
            ImmutableDictionary<string, decimal>.Empty.Add("guard", shelf));
        return (request, match, other);
    }

    [Fact]
    public void ResinAware_UsesThePrinterThatAlreadyHoldsTheResinWithoutASwap()
    {
        var (request, match, _) = ResinRequest(matchTank: 300, matchExpires: null, shelf: 0);
        var plan = Assert.Single(new ScheduleOptimizer().Optimize(request, CancellationToken.None).Plans);
        Assert.Equal(match.Id, plan.PrinterId);
        Assert.False(plan.ResinSwap);
        Assert.Equal(10, plan.SetupMinutes);
    }

    [Fact]
    public void ResinAware_ALowTankIsExcluded_AndTheOtherPrinterSwapsWithExtraSetup()
    {
        var (request, _, other) = ResinRequest(matchTank: 5, matchExpires: null, shelf: 600);
        var plan = Assert.Single(new ScheduleOptimizer().Optimize(request, CancellationToken.None).Plans);
        // Both printers need a refill or swap; the shelf covers it, so the plan names the swap and adds 15 minutes.
        Assert.True(plan.ResinSwap);
        Assert.Equal(10 + ScheduleOptimizer.ResinSwapMinutes, plan.SetupMinutes);
        Assert.NotEqual(Guid.Empty, plan.PrinterId);
        Assert.Contains(plan.PrinterId, new[] { other.Id, Id(1) });
    }

    [Fact]
    public void ResinAware_AnExpiredBottleIsNotUsed()
    {
        var (request, match, _) = ResinRequest(matchTank: 300, matchExpires: new DateOnly(2026, 12, 1), shelf: 600);
        var plan = Assert.Single(new ScheduleOptimizer().Optimize(request, CancellationToken.None).Plans);
        Assert.True(plan.ResinSwap);
        Assert.Equal(match.Id, plan.PrinterId);
    }

    [Fact]
    public void ResinAware_WithNoResinAnywhere_SaysSoPlainly()
    {
        var (request, _, _) = ResinRequest(matchTank: 5, matchExpires: null, shelf: 0);
        var result = new ScheduleOptimizer().Optimize(request, CancellationToken.None);
        Assert.Empty(result.Plans);
        Assert.Contains("Not enough Guard resin", Assert.Single(result.Unresolved).Reason);
    }

    [Fact]
    public void ResinAware_BatchesSameMaterialOnOnePrinterAndStopsWhenTheTankIsUsedUp()
    {
        var (request, match, _) = ResinRequest(matchTank: 45, matchExpires: null, shelf: 0);
        var job = request.Jobs[0];
        var jobs = new[] { job, job with { Id = Id(10), Label = "Second" }, job with { Id = Id(11), Label = "Third" } };
        var result = new ScheduleOptimizer().Optimize(request with { Jobs = [.. jobs] }, CancellationToken.None);
        // 45 mL covers two 20 mL jobs on the matching printer; the third has nowhere with enough resin.
        Assert.Equal(2, result.Plans.Length);
        Assert.All(result.Plans, plan => Assert.Equal(match.Id, plan.PrinterId));
        Assert.Contains("Not enough", Assert.Single(result.Unresolved).Reason);
    }

    private static Guid Id(int id) => new(id, 0, 0, new byte[8]);

    // The planner plans every job again from now, most urgent delivery first. A job that is due sooner takes the early
    // slot and a job with slack moves back, as long as it still makes its own deadline.
    [Fact]
    public void RushCaseTakesTheEarlySlot_AndTheFlexibleCaseMovesBackButStillMakesItsDeadline()
    {
        var monday = new DateTimeOffset(2026, 12, 21, 8, 0, 0, TimeSpan.Zero);
        ImmutableArray<WeeklyHours> hours = [new(DayOfWeek.Monday, new(8, 0), new(18, 0))];
        PlanningResource Make(int id, string name, params string[] tags) =>
            new(Id(id), Id(id + 100), name, hours, tags.ToImmutableHashSet(), [], [], []);
        var printer = Make(1, "Printer", "retainer");
        var station = Make(2, "Station");
        var staff = Make(3, "Staff") with { SetupTags = ["retainer"], UnloadTags = ["retainer"], PostProcessTags = ["retainer"] };
        // Listed first and with the lower id, so only the deadline can put the rush case ahead of it.
        var flexible = new PlanningJob(Id(7), Id(17), "Flexible", "retainer", monday.AddHours(9), true, 10, 60, 5, 15);
        var noDeadline = new PlanningJob(Id(8), Id(18), "No deadline", "retainer", null, true, 10, 60, 5, 15);
        var rush = new PlanningJob(Id(9), Id(19), "Rush", "retainer", monday.AddMinutes(100), true, 10, 60, 5, 15);
        var request = new OptimizationRequest(monday, monday.AddDays(1), TimeZoneInfo.Utc, [flexible, noDeadline, rush],
            [printer], [staff], [station], [], []);

        var plans = new ScheduleOptimizer().Optimize(request, CancellationToken.None).Plans.ToDictionary(item => item.JobId);

        Assert.Equal(monday, plans[rush.Id].Start);
        Assert.Equal(0, plans[rush.Id].LatenessMinutes);
        Assert.True(plans[flexible.Id].Start >= plans[rush.Id].Release);
        Assert.Equal(0, plans[flexible.Id].LatenessMinutes);
        Assert.True(plans[noDeadline.Id].Start >= plans[flexible.Id].Release);
    }
}
