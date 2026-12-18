using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DentalPMS.Tests;

// Own class, so its own database. The board offers a button only when the step can run; this keeps the board and the
// server from drifting apart: every offered step must succeed and every withheld step must be refused.
public sealed class ReadinessContractTests(PmsTestHost host) : IClassFixture<PmsTestHost>
{
    private static readonly string[] Users = ["admin", "frontdesk", "provider", "provider2"];

    [Fact]
    public async Task EveryStepTheBoardWithholdsIsRefused_AndEveryStepItOffersWorks()
    {
        await using (var seed = host.Services.CreateAsyncScope())
        {
            await DemoSeed.ApplyAsync(seed.ServiceProvider, PmsTestHost.Password, CancellationToken.None);
            var database = seed.ServiceProvider.GetRequiredService<PmsDbContext>();
            await ProductionShowcaseSeed.ApplyAsync(database, DateTimeOffset.UtcNow, CancellationToken.None);
        }

        var withheld = 0;
        var offered = 0;
        foreach (var user in Users)
        {
            using var client = await host.SignInAsAsync(user);
            foreach (var row in (await BoardAsync(client)).Where(row => row.GetProperty("next").ValueKind == JsonValueKind.Object))
            {
                if (row.GetProperty("next").GetProperty("ready").GetBoolean()) continue;
                using var refused = await ActAsync(client, row);
                Assert.True(refused.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.Forbidden or HttpStatusCode.BadRequest,
                    $"{user}: board withheld '{row.GetProperty("next").GetProperty("action").GetString()}' for " +
                    $"{row.GetProperty("id").GetGuid()} ({row.GetProperty("next").GetProperty("waitingOn").GetString()}) but the server said {(int)refused.StatusCode}.");
                withheld++;
            }

            // Acting changes what is ready, so take one offered step at a time and read the board again.
            var tried = new HashSet<Guid>();
            for (var round = 0; round < 8; round++)
            {
                var next = (await BoardAsync(client)).FirstOrDefault(row =>
                    row.GetProperty("next").ValueKind == JsonValueKind.Object &&
                    row.GetProperty("next").GetProperty("ready").GetBoolean() && tried.Add(row.GetProperty("id").GetGuid()));
                if (next.ValueKind != JsonValueKind.Object) break;
                using var done = await ActAsync(client, next);
                Assert.True(done.StatusCode == HttpStatusCode.OK,
                    $"{user}: board offered '{next.GetProperty("next").GetProperty("action").GetString()}' for " +
                    $"{next.GetProperty("id").GetGuid()} but the server said {(int)done.StatusCode}: {await done.Content.ReadAsStringAsync()}");
                offered++;
            }
        }

        Assert.True(withheld > 0, "the showcase should include steps that cannot run yet");
        Assert.True(offered > 0, "the showcase should include steps that can run");
    }

    private static async Task<List<JsonElement>> BoardAsync(HttpClient client)
    {
        var from = Uri.EscapeDataString(DateTimeOffset.UtcNow.AddDays(-1).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"));
        var to = Uri.EscapeDataString(DateTimeOffset.UtcNow.AddDays(7).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"));
        var board = await client.GetFromJsonAsync<JsonElement>($"/api/v1/production/board?from={from}&to={to}");
        return board.GetProperty("cases").EnumerateArray().ToList();
    }

    private static Task<HttpResponseMessage> ActAsync(HttpClient client, JsonElement row)
        => PmsTestHost.SendVerifiedAsync(client, HttpMethod.Post,
            $"/api/v1/production/jobs/{row.GetProperty("jobId").GetGuid()}/{row.GetProperty("next").GetProperty("action").GetString()}",
            new { version = row.GetProperty("jobVersion").GetGuid() });
}
