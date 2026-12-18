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

    private static Guid Id(int id) => new(id, 0, 0, new byte[8]);
}
