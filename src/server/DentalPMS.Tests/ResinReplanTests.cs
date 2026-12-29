using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DentalPMS.Tests;

// Own class, so its own database: it empties every tank and replanning touches every planned job.
public sealed class ResinReplanTests(PmsTestHost host) : IClassFixture<PmsTestHost>
{
    [Fact]
    public async Task ReplanningAJobThatNeedsASwap_AddsTheExtraSetupTimeOnce()
    {
        await using var scope = host.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
        await DemoSeed.ApplyAsync(scope.ServiceProvider, PmsTestHost.Password, CancellationToken.None);
        // The printers come back in steps, so each replan has a reason to move the job earlier.
        int[] outages = [5, 4, 2];
        foreach (var resource in await database.Printers.Select(item => item.ResourceId).ToListAsync())
            foreach (var days in outages)
                database.ResourceUnavailability.Add(new ResourceUnavailability
                {
                    Id = Guid.NewGuid(),
                    ResourceId = resource,
                    StartAt = DateTimeOffset.UtcNow.AddDays(-1),
                    EndAt = DateTimeOffset.UtcNow.AddDays(days),
                    Reason = $"Outage {days}"
                });
        await database.SaveChangesAsync();
        await database.Printers.ExecuteUpdateAsync(set => set.SetProperty(item => item.TankMl, 1m));

        using var admin = await host.SignInAsAsync("admin");
        var jobId = await OrderNightGuardAsync();
        var last = await JobAsync();
        Assert.Equal((25, 15), (last.SetupMinutes, last.ResinSwapMinutes));

        var moves = 0;
        foreach (var days in outages)
        {
            await database.ResourceUnavailability.Where(item => item.Reason == $"Outage {days}").ExecuteDeleteAsync();
            using var replan = await PmsTestHost.SendVerifiedAsync(admin, HttpMethod.Post, "/api/v1/production/replan", new { });
            replan.EnsureSuccessStatusCode();
            var job = await JobAsync();
            Assert.Equal((25, 15), (job.SetupMinutes, job.ResinSwapMinutes));
            if (job.PlannedStart < last.PlannedStart) moves++;
            last = job;
        }

        // A weekend can make two outages end on the same working day, so not every step has to move it.
        Assert.True(moves >= 1, "replanning never moved the job");

        Task<Api.Features.Manufacturing.PrintJob> JobAsync() => database.PrintJobs.AsNoTracking().SingleAsync(item => item.Id == jobId);
    }

    private async Task<Guid> OrderNightGuardAsync()
    {
        using var provider = await host.SignInAsAsync("provider");
        using var desk = await host.SignInAsAsync("frontdesk");
        var patient = DemoSeed.DemoId(7, 6);
        var plan = await PostAsync(provider, "/api/v1/treatment-plans", new { patientId = patient, name = "Synthetic appliance plan" });
        var item = await PostAsync(provider, $"/api/v1/treatment-plans/{plan.GetProperty("id").GetGuid()}/items", new { catalogId = DemoSeed.DemoId(10, 7) });

        using var csrf = JsonDocument.Parse(await desk.GetStringAsync("/api/v1/auth/csrf"));
        using var upload = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/patients/{patient}/scans?fileName=guard.stl");
        upload.Headers.Add("X-CSRF-TOKEN", csrf.RootElement.GetProperty("token").GetString());
        upload.Content = new ByteArrayContent(Encoding.ASCII.GetBytes("solid synthetic\nendsolid synthetic\n"));
        upload.Content.Headers.ContentType = new("application/octet-stream");
        using var uploaded = await desk.SendAsync(upload);
        uploaded.EnsureSuccessStatusCode();
        var scan = (await uploaded.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var order = await PostAsync(desk, "/api/v1/appliance-orders/plan", new { treatmentItemId = item.GetProperty("id").GetGuid(), scanId = scan });
        var confirmed = await PostAsync(desk, $"/api/v1/appliance-orders/{order.GetProperty("id").GetGuid()}/confirm", new { });
        return confirmed.GetProperty("jobId").GetGuid();
    }

    private static async Task<JsonElement> PostAsync(HttpClient client, string path, object body)
    {
        using var response = await PmsTestHost.SendVerifiedAsync(client, HttpMethod.Post, path, body);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
}
