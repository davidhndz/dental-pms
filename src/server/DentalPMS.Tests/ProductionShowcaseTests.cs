using System.Net.Http.Json;
using System.Text.Json;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DentalPMS.Tests;

// Own class, so its own database: the showcase fills printers and staff time that other tests plan against.
public sealed class ProductionShowcaseTests(PmsTestHost host) : IClassFixture<PmsTestHost>
{
    [Fact]
    public async Task ProductionShowcase_SeedsEveryStageWithoutBreakingTheOverlapRules_AndIsIdempotent()
    {
        await using (var seed = host.Services.CreateAsyncScope())
        {
            await DemoSeed.ApplyAsync(seed.ServiceProvider, PmsTestHost.Password, CancellationToken.None);
        }

        await using (var scope = host.Services.CreateAsyncScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
            await ProductionShowcaseSeed.ApplyAsync(database, DateTimeOffset.UtcNow, CancellationToken.None);
        }

        await using (var scope = host.Services.CreateAsyncScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
            var before = await database.PrintJobs.CountAsync();
            await ProductionShowcaseSeed.ApplyAsync(database, DateTimeOffset.UtcNow, CancellationToken.None);
            Assert.Equal(before, await database.PrintJobs.CountAsync());
        }

        using var desk = await host.SignInAsAsync("frontdesk");
        var from = Uri.EscapeDataString(DateTimeOffset.UtcNow.AddDays(-1).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"));
        var to = Uri.EscapeDataString(DateTimeOffset.UtcNow.AddDays(7).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"));
        var board = await desk.GetFromJsonAsync<JsonElement>($"/api/v1/production/board?from={from}&to={to}");
        var stages = board.GetProperty("cases").EnumerateArray().Select(row => row.GetProperty("stage").GetString()).ToHashSet();
        foreach (var stage in new[] { "NeedsOrder", "Waiting", "Scheduled", "Printing", "Unloading", "Finishing", "Ready", "Fitted", "Failed" })
            Assert.Contains(stage, stages);
        Assert.True(board.GetProperty("cases").GetArrayLength() >= 20);
        Assert.Contains(board.GetProperty("cases").EnumerateArray(), row => row.GetProperty("risk").ValueKind == JsonValueKind.String);
    }

    [Fact]
    public async Task ProductionShowcase_RunningPrintsDoNotBlockTheWholeWeekForWaitingCases()
    {
        await using (var seed = host.Services.CreateAsyncScope())
        {
            await DemoSeed.ApplyAsync(seed.ServiceProvider, PmsTestHost.Password, CancellationToken.None);
            var database = seed.ServiceProvider.GetRequiredService<PmsDbContext>();
            await ProductionShowcaseSeed.ApplyAsync(database, DateTimeOffset.UtcNow, CancellationToken.None);
        }

        using var desk = await host.SignInAsAsync("frontdesk");
        using var response = await PmsTestHost.SendVerifiedAsync(desk, HttpMethod.Post, "/api/v1/production/recommendations", new { });
        var proposal = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(proposal.GetProperty("result").GetProperty("plans").GetArrayLength() >= 1);
    }
}
