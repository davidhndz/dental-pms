using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DentalPMS.Api.Features.Manufacturing;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DentalPMS.Tests;

public sealed class RecommendationTests(PmsTestHost host) : IClassFixture<PmsTestHost>
{
    private const string Base = "/api/v1/production";

    [Fact]
    public async Task UpdatedAvailabilityInvalidatesProposal_AndLateWriteFailureRollsBackEntireBatch()
    {
        await using var scope = host.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
        await DemoSeed.ApplyAsync(scope.ServiceProvider, PmsTestHost.Password, CancellationToken.None);
        using var admin = await host.SignInAsAsync("admin");
        using var desk = await host.SignInAsAsync("frontdesk");

        var waiting = await PostOk(admin, "recommendations", new { });
        Assert.Empty(waiting.GetProperty("result").GetProperty("plans").EnumerateArray());
        Assert.Contains("Confirm approved", waiting.GetProperty("result").GetProperty("unresolved")[0].GetProperty("reason").GetString());

        var rows = await admin.GetFromJsonAsync<JsonElement>($"{Base}/requirements");
        var first = rows[0].GetProperty("requirement");
        var treatment = first.GetProperty("treatmentItemId").GetGuid();
        await Approve(admin, first);
        var second = await PostOk(admin, "requirements", new
        {
            treatmentItemId = treatment,
            requiredBy = DateTimeOffset.UtcNow.AddDays(6).ToString("O"),
            compatibilityTag = "night-guard-resin"
        });
        await Approve(admin, second);
        await PostOk(admin, "jobs", new
        {
            requirementId = second.GetProperty("id").GetGuid(),
            estimates = new { setup = 10, print = 45, unload = 5, postProcess = 20 }
        });

        var original = await PostOk(admin, "recommendations", new { });
        var originalId = original.GetProperty("id").GetGuid();
        var plans = original.GetProperty("result").GetProperty("plans");
        Assert.Equal(2, plans.GetArrayLength());
        await CheckStale(desk, originalId);

        var setup = await admin.GetFromJsonAsync<JsonElement>($"{Base}/setup");
        var staffId = plans[0].GetProperty("setupStaffId").GetGuid();
        var resourceId = setup.GetProperty("staff").EnumerateArray().Single(item => item.GetProperty("id").GetGuid() == staffId)
            .GetProperty("resourceId").GetGuid();
        var chosenStart = plans[0].GetProperty("start").GetDateTimeOffset();
        await PostOk(admin, $"resources/{resourceId}/unavailable", new
        {
            start = chosenStart.ToString("O"),
            end = chosenStart.AddMinutes(10).ToString("O"),
            reason = "Synthetic staff absence"
        });
        await CheckStale(admin, originalId);
        Assert.Equal(0, await database.PrintJobs.CountAsync(item => item.Status == PrintJobStatus.Scheduled));

        var refreshed = await PostOk(admin, "recommendations", new { });
        var current = refreshed.GetProperty("result").GetProperty("plans");
        Assert.Equal(2, current.GetArrayLength());
        Assert.All(current.EnumerateArray(), item =>
            Assert.False(item.GetProperty("setupStaffId").GetGuid() == staffId &&
                item.GetProperty("start").GetDateTimeOffset() < chosenStart.AddMinutes(10) &&
                item.GetProperty("setupEnd").GetDateTimeOffset() > chosenStart));

        var lastJob = current[1].GetProperty("jobId").GetGuid();
        var refreshedId = refreshed.GetProperty("id").GetGuid();
        // Fail the second write after the first has staged its job and reservations in the transaction.
        await database.Database.ExecuteSqlRawAsync("""
            CREATE TABLE test_rejected_proposal_job (job_id uuid NOT NULL);
            CREATE FUNCTION reject_second_proposal_job() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                IF NEW.id = (SELECT job_id FROM test_rejected_proposal_job) AND NEW.status = 'Scheduled' THEN
                    RAISE EXCEPTION 'forced reservation conflict' USING ERRCODE = '23P01',
                        CONSTRAINT = 'ex_resource_reservation_no_overlap';
                END IF;
                RETURN NEW;
            END $$;
            CREATE TRIGGER reject_second_proposal_job BEFORE UPDATE ON print_job
            FOR EACH ROW EXECUTE FUNCTION reject_second_proposal_job();
            """);
        await database.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO test_rejected_proposal_job (job_id) VALUES ({lastJob})");
        try
        {
            await CheckStale(admin, refreshedId);
            Assert.Equal(0, await database.PrintJobs.CountAsync(item => item.Status == PrintJobStatus.Scheduled));
            Assert.False(await database.Reservations.AnyAsync(item => item.PrintJobId != null || item.ProductionTaskId != null));
        }
        finally
        {
            await database.Database.ExecuteSqlRawAsync("""
                DROP TRIGGER reject_second_proposal_job ON print_job;
                DROP FUNCTION reject_second_proposal_job();
                DROP TABLE test_rejected_proposal_job;
                """);
        }

        var attempts = await Task.WhenAll(
            PmsTestHost.SendVerifiedAsync(admin, HttpMethod.Post, $"{Base}/recommendations/{refreshedId}/apply", new { }),
            PmsTestHost.SendVerifiedAsync(admin, HttpMethod.Post, $"{Base}/recommendations/{refreshedId}/apply", new { }));
        using var winner = Assert.Single(attempts, item => item.IsSuccessStatusCode);
        using var loser = Assert.Single(attempts, item => item.StatusCode == HttpStatusCode.Conflict);
        var applied = await winner.Content.ReadFromJsonAsync<JsonElement>();
        var stale = await loser.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("STALE_PROPOSAL", stale.GetProperty("code").GetString());
        Assert.Equal(2, applied.GetProperty("scheduledJobs").GetArrayLength());
        Assert.Equal(2, await database.PrintJobs.CountAsync(item => item.Status == PrintJobStatus.Scheduled));
        Assert.Equal(10, await database.Reservations.CountAsync(item => item.PrintJobId != null || item.ProductionTaskId != null));
        await CheckStale(admin, refreshedId);
    }

    private static async Task Approve(HttpClient client, JsonElement requirement)
    {
        var id = requirement.GetProperty("id").GetGuid();
        await PostOk(client, $"requirements/{id}/confirm-input", new { version = requirement.GetProperty("version").GetGuid() });
    }

    private static async Task CheckStale(HttpClient client, Guid proposal)
    {
        using var response = await PmsTestHost.SendVerifiedAsync(client, HttpMethod.Post, $"{Base}/recommendations/{proposal}/apply", new { });
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("STALE_PROPOSAL", problem.GetProperty("code").GetString());
    }

    private static async Task<JsonElement> PostOk(HttpClient client, string path, object body)
    {
        using var response = await PmsTestHost.SendVerifiedAsync(client, HttpMethod.Post, $"{Base}/{path}", body);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
}
