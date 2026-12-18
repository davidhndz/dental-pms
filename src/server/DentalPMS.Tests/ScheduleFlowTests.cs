using System.Net.Http.Json;
using System.Text.Json;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DentalPMS.Tests;

// Own class, so its own database: replanning touches every waiting and planned job.
public sealed class ScheduleFlowTests(PmsTestHost host) : IClassFixture<PmsTestHost>
{
    [Fact]
    public async Task Replan_NeverMakesAnyJobLaterAgainstItsDeadline_AndASecondPassChangesNothing()
    {
        await using (var seed = host.Services.CreateAsyncScope())
        {
            await DemoSeed.ApplyAsync(seed.ServiceProvider, PmsTestHost.Password, CancellationToken.None);
            var database = seed.ServiceProvider.GetRequiredService<PmsDbContext>();
            await ProductionShowcaseSeed.ApplyAsync(database, DateTimeOffset.UtcNow, CancellationToken.None);
        }

        using var admin = await host.SignInAsAsync("admin");
        var before = await LateMinutesAsync(admin);

        using var first = await PmsTestHost.SendVerifiedAsync(admin, HttpMethod.Post, "/api/v1/production/replan", new { });
        Assert.True(first.IsSuccessStatusCode);
        var outcome = await first.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(string.IsNullOrWhiteSpace(outcome.GetProperty("message").GetString()));

        var after = await LateMinutesAsync(admin);
        foreach (var (id, late) in before.Where(item => after.ContainsKey(item.Key)))
            Assert.True(after[id] <= late + 1, $"case {id} got later against its deadline: {late} to {after[id]} minutes");

        using var second = await PmsTestHost.SendVerifiedAsync(admin, HttpMethod.Post, "/api/v1/production/replan", new { });
        var again = await second.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(again.GetProperty("applied").GetBoolean(), again.GetProperty("message").GetString());
    }

    // Minutes each planned case is expected to finish after its deadline (0 when on time or without one).
    private static async Task<Dictionary<Guid, double>> LateMinutesAsync(HttpClient client)
    {
        var from = Uri.EscapeDataString(DateTimeOffset.UtcNow.AddDays(-1).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"));
        var to = Uri.EscapeDataString(DateTimeOffset.UtcNow.AddDays(7).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"));
        var board = await client.GetFromJsonAsync<JsonElement>($"/api/v1/production/board?from={from}&to={to}");
        var result = new Dictionary<Guid, double>();
        foreach (var row in board.GetProperty("cases").EnumerateArray())
        {
            if (row.GetProperty("stage").GetString() is not ("Scheduled" or "Waiting")) continue;
            if (row.GetProperty("neededBy").ValueKind != JsonValueKind.String || row.GetProperty("readyAt").ValueKind != JsonValueKind.String) continue;
            result[row.GetProperty("id").GetGuid()] = Math.Max(0,
                (row.GetProperty("readyAt").GetDateTimeOffset() - row.GetProperty("neededBy").GetDateTimeOffset()).TotalMinutes);
        }

        return result;
    }
}
