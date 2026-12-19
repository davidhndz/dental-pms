using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using DentalPMS.Api.Features.Manufacturing;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DentalPMS.Tests;

/// <summary>Clearing a printer is one confirmation, and it hands the printer to the next waiting job.</summary>
public sealed class PrinterQueueTests(PmsTestHost host) : IClassFixture<PmsTestHost>
{
    private static readonly byte[] Stl = Encoding.ASCII.GetBytes("solid synthetic\nendsolid synthetic\n");

    private sealed class TestClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PrinterCleared_FinishesTheJobInOneStep_AndPullsTheNextJobForward(bool autoStart)
    {
        await using (var seed = host.Services.CreateAsyncScope())
            await DemoSeed.ApplyAsync(seed.ServiceProvider, PmsTestHost.Password, CancellationToken.None);

        // Orders are placed on a fixed weekday morning, so the plan never depends on what day the tests run.
        var ordering = new TestClock { Now = WeekdayMorning() };
        using var provider = await host.SignInAsAsync("provider", ordering);
        using var desk = await host.SignInAsAsync("frontdesk", ordering);
        // Each case gets its own patients and printer queue, because the cases share one database.
        var offset = autoStart ? 3 : 1;
        var first = await OrderAsync(provider, desk, Id(7, offset));
        var second = await OrderAsync(provider, desk, Id(7, offset + 1));

        await using var scope = host.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
        var one = await database.PrintJobs.AsNoTracking().SingleAsync(job => job.Id == first);
        var two = await database.PrintJobs.AsNoTracking().SingleAsync(job => job.Id == second);
        Assert.Equal(one.PrinterId, two.PrinterId);
        var queued = (one.PlannedStart < two.PlannedStart ? (one, two) : (two, one));
        var (running, waiting) = queued;
        var waitingStart = waiting.PlannedStart!.Value;

        // The first job is mid-print, as if staff had set it up and started it.
        var started = running.PlannedStart!.Value;
        await using (var write = host.Services.CreateAsyncScope())
        {
            var db = write.ServiceProvider.GetRequiredService<PmsDbContext>();
            var job = await db.PrintJobs.SingleAsync(item => item.Id == running.Id);
            job.ActualSetupAt = started;
            job.ActualPrintAt = started.AddMinutes(running.SetupMinutes);
            job.Status = PrintJobStatus.Printing;
            var setup = await db.ProductionTasks.SingleAsync(task => task.PrintJobId == job.Id && task.Type == ProductionTaskType.Setup);
            setup.Status = ProductionTaskStatus.Completed;
            setup.ActualStart = started;
            setup.ActualEnd = job.ActualPrintAt;
            job.MarkChanged(setup.StaffId, started);
            await db.SaveChangesAsync();
        }

        var unload = await database.ProductionTasks.AsNoTracking().SingleAsync(task =>
            task.PrintJobId == running.Id && task.Type == ProductionTaskType.Unload);
        var name = await database.Staff.Where(staff => staff.Id == unload.StaffId).Select(staff => staff.Name).SingleAsync();
        var login = name == "Practice Administrator" ? "admin" : "provider";
        var clock = new TestClock { Now = started.AddMinutes(running.SetupMinutes + running.PrintMinutes + 1) };
        using var operatorClient = await host.SignInAsAsync(login, clock,
            new Dictionary<string, string?> { ["Production:AutoStartNextPrint"] = autoStart ? "true" : "false" });
        var version = (await database.PrintJobs.AsNoTracking().SingleAsync(job => job.Id == running.Id)).Version;

        // One confirmation straight from Printing: no separate "start unloading" step.
        using var cleared = await PmsTestHost.SendVerifiedAsync(operatorClient, HttpMethod.Post,
            $"/api/v1/production/jobs/{running.Id}/release", new { version });
        Assert.Equal(HttpStatusCode.OK, cleared.StatusCode);
        var body = await cleared.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("PostProcessing", body.GetProperty("status").GetString());
        Assert.NotEqual(JsonValueKind.Null, body.GetProperty("actualReleaseAt").ValueKind);

        await using var check = host.Services.CreateAsyncScope();
        var verify = check.ServiceProvider.GetRequiredService<PmsDbContext>();
        var done = await verify.ProductionTasks.AsNoTracking().SingleAsync(task =>
            task.PrintJobId == running.Id && task.Type == ProductionTaskType.Unload);
        Assert.Equal(ProductionTaskStatus.Completed, done.Status);

        // The waiting job now starts as soon as the printer allowed it, not at its original time.
        var moved = await verify.PrintJobs.AsNoTracking().SingleAsync(job => job.Id == waiting.Id);
        Assert.True(moved.PlannedStart < waitingStart, $"{moved.PlannedStart} should be before {waitingStart}");
        Assert.True(moved.PlannedStart > clock.Now && moved.PlannedStart <= clock.Now.AddMinutes(2));
        // Only the demo setting starts the print itself; otherwise a person is prompted to set it up.
        Assert.Equal(autoStart ? PrintJobStatus.Printing : PrintJobStatus.Scheduled, moved.Status);
        Assert.Equal(autoStart, moved.ActualPrintAt.HasValue);

        // Leave the shared printer, staff and station free for the other case.
        await using var cleanup = host.Services.CreateAsyncScope();
        var tidy = cleanup.ServiceProvider.GetRequiredService<PmsDbContext>();
        foreach (var job in await tidy.PrintJobs.Where(item => item.ActualSetupAt != null && item.ActualReleaseAt == null).ToListAsync())
            job.ActualReleaseAt = clock.Now;
        foreach (var hold in await tidy.Reservations.Where(item => item.ReleasedAt == null).ToListAsync())
            hold.Release(clock.Now);
        await tidy.SaveChangesAsync();
    }

    private static async Task<Guid> OrderAsync(HttpClient provider, HttpClient desk, Guid patient)
    {
        using var plan = await PostAsync(provider, "/api/v1/treatment-plans", new { patientId = patient, name = "Synthetic appliance plan" });
        var planId = (await plan.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        using var item = await PostAsync(provider, $"/api/v1/treatment-plans/{planId}/items", new { catalogId = Id(10, 10) });
        item.EnsureSuccessStatusCode();
        var itemId = (await item.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        using var csrf = JsonDocument.Parse(await desk.GetStringAsync("/api/v1/auth/csrf"));
        using var upload = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/patients/{patient}/scans?fileName=queue.stl");
        upload.Headers.Add("X-CSRF-TOKEN", csrf.RootElement.GetProperty("token").GetString());
        upload.Content = new ByteArrayContent(Stl);
        upload.Content.Headers.ContentType = new("application/octet-stream");
        using var uploaded = await desk.SendAsync(upload);
        uploaded.EnsureSuccessStatusCode();
        var scan = (await uploaded.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        using var planned = await PostAsync(desk, "/api/v1/appliance-orders/plan", new { treatmentItemId = itemId, scanId = scan });
        planned.EnsureSuccessStatusCode();
        var orderId = (await planned.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        using var confirmed = await PostAsync(desk, $"/api/v1/appliance-orders/{orderId}/confirm", new { });
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
        var orders = await desk.GetFromJsonAsync<JsonElement>($"/api/v1/patients/{patient}/appliance-orders");
        return orders.EnumerateArray().Single().GetProperty("jobId").GetGuid();
    }

    /// <summary>10:00 in the practice's timezone on the Wednesday at least three days from now.</summary>
    private static DateTimeOffset WeekdayMorning()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("America/Los_Angeles");
        var date = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, zone).Date.AddDays(3);
        while (date.DayOfWeek != DayOfWeek.Wednesday) date = date.AddDays(1);
        return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(date.AddHours(10), zone), TimeSpan.Zero);
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, string path, object body) =>
        PmsTestHost.SendVerifiedAsync(client, HttpMethod.Post, path, body);

    private static Guid Id(int group, int number) => Guid.Parse($"da100000-0000-4000-8{group:x3}-{number:D12}");
}
