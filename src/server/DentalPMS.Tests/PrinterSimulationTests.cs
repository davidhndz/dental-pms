using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using DentalPMS.Api.Features.Manufacturing;
using DentalPMS.Api.Features.Materials;
using DentalPMS.Api.Features.Notifications;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DentalPMS.Tests;

/// <summary>The simulated printer reports progress and resin use, and staff can refill the tank.</summary>
public sealed class PrinterSimulationTests(PmsTestHost host) : IClassFixture<PmsTestHost>
{
    private static readonly byte[] Stl = Encoding.ASCII.GetBytes("solid synthetic\nendsolid synthetic\n");

    private sealed class TestClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public async Task Tick_ReportsProgressAndResinUse_ThenFinishesThePrint()
    {
        var (jobId, printerId, clock) = await StartPrintingAsync(Id(7, 1));
        var control = new SimulatorControl { Enabled = true, Speed = 1 };
        var tank = (await Read(printerId)).TankMl;

        await Tick(clock, control);
        var started = await ReadJob(jobId);
        Assert.NotNull(started.TelemetryProgress);

        // Ten real minutes of a 60 minute print, at normal speed.
        clock.Now = clock.Now.AddMinutes(10);
        await Tick(clock, control);
        var running = await ReadJob(jobId);
        var expected = 10.0 / running.PrintMinutes;
        Assert.InRange(running.TelemetryProgress!.Value, expected - 0.02, expected + 0.02);
        Assert.True(running.ResinUsedMl > 0);
        Assert.Equal(tank - (running.ResinUsedMl - started.ResinUsedMl), (await Read(printerId)).TankMl, 1);
        Assert.Equal(PrintJobStatus.Printing, running.Status);

        // Paused printers do not move.
        control.Paused = true;
        clock.Now = clock.Now.AddMinutes(10);
        await Tick(clock, control);
        Assert.Equal(running.TelemetryProgress, (await ReadJob(jobId)).TelemetryProgress);

        control.Paused = false;
        clock.Now = clock.Now.AddMinutes(500);
        await Tick(clock, control);
        var done = await ReadJob(jobId);
        Assert.Equal(PrintJobStatus.AwaitingUnload, done.Status);
        Assert.Equal(1.0, done.TelemetryProgress);
        Assert.NotNull(done.ActualPrintEndAt);
        await using var scope = host.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
        Assert.Contains(await database.PrinterEvents.Where(item => item.PrintJobId == jobId).ToListAsync(),
            item => item.Kind == PrinterEventKind.PrintFinished);
        Assert.Equal("Finished", (await Read(printerId)).TelemetryState);
    }

    [Fact]
    public async Task Tick_WarnsOnceWhenResinGetsLow_AndFailsThePrintWhenItRunsOut()
    {
        var (jobId, printerId, clock) = await StartPrintingAsync(Id(7, 3));
        var control = new SimulatorControl { Enabled = true, Speed = 1 };
        await Tick(clock, control);

        // Leave just enough for the warning line to be crossed during this print, then not enough to finish.
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
            var printer = await database.Printers.SingleAsync(item => item.Id == printerId);
            printer.TankMl = printer.TankCapacityMl * 0.2m + 3;
            await database.SaveChangesAsync();
        }

        clock.Now = clock.Now.AddMinutes(20);
        await Tick(clock, control);
        await Tick(clock, control);
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
            Assert.Single(await database.PrinterEvents.Where(item => item.PrinterId == printerId &&
                item.Kind == PrinterEventKind.ResinLow).ToListAsync());
            var printer = await database.Printers.SingleAsync(item => item.Id == printerId);
            printer.TankMl = 0.5m;
            await database.SaveChangesAsync();
        }

        clock.Now = clock.Now.AddMinutes(10);
        await Tick(clock, control);
        var failed = await ReadJob(jobId);
        Assert.Equal(PrintJobStatus.Failed, failed.Status);
        Assert.Equal("Resin ran out mid-print.", failed.OutcomeReason);
        Assert.Equal("Fault", (await Read(printerId)).TelemetryState);
        await using var check = host.Services.CreateAsyncScope();
        var verify = check.ServiceProvider.GetRequiredService<PmsDbContext>();
        Assert.Contains(await verify.PrinterEvents.Where(item => item.PrinterId == printerId).ToListAsync(),
            item => item.Kind == PrinterEventKind.ResinEmpty);
        Assert.All(await verify.ProductionTasks.Where(task => task.PrintJobId == jobId && task.Type != ProductionTaskType.Setup).ToListAsync(),
            task => Assert.Equal(ProductionTaskStatus.Cancelled, task.Status));
    }

    [Fact]
    public async Task Refill_MovesResinFromABottle_AndRefusesExpiredBottlesAndUnconfirmedSwaps()
    {
        await SeedAsync();
        using var admin = await host.SignInAsAsync("admin");
        var materials = await admin.GetFromJsonAsync<JsonElement>("/api/v1/production/materials");
        var printer = materials.GetProperty("printers").EnumerateArray().First(item => item.GetProperty("loadedResinTag").ValueKind == JsonValueKind.String);
        var id = printer.GetProperty("id").GetGuid();
        var tag = printer.GetProperty("loadedResinTag").GetString();
        var tank = printer.GetProperty("tankMl").GetDecimal();
        var lot = materials.GetProperty("lots").EnumerateArray().First(item =>
            item.GetProperty("resinTag").GetString() == tag && item.GetProperty("remainingMl").GetDecimal() > 150);
        var other = materials.GetProperty("lots").EnumerateArray().First(item => item.GetProperty("resinTag").GetString() != tag);

        using var swap = await PmsTestHost.SendVerifiedAsync(admin, HttpMethod.Post, $"/api/v1/production/printers/{id}/refill",
            new { lotId = other.GetProperty("id").GetGuid(), swap = false });
        Assert.Equal(HttpStatusCode.Conflict, swap.StatusCode);

        using var added = await PmsTestHost.SendVerifiedAsync(admin, HttpMethod.Post, $"/api/v1/production/printers/{id}/refill",
            new { lotId = lot.GetProperty("id").GetGuid(), ml = 100, swap = false });
        Assert.Equal(HttpStatusCode.OK, added.StatusCode);
        var after = await added.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(Math.Min(500m, tank + 100m), after.GetProperty("tankMl").GetDecimal());
        Assert.Equal(lot.GetProperty("remainingMl").GetDecimal() - (after.GetProperty("tankMl").GetDecimal() - tank),
            after.GetProperty("lotRemainingMl").GetDecimal());

        await using (var scope = host.Services.CreateAsyncScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
            var expired = new ResinLot
            {
                Id = Guid.NewGuid(),
                ResinTag = tag!,
                LotCode = "EXPIRED-1",
                VolumeMl = 100,
                RemainingMl = 100,
                ExpiresOn = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-1)
            };
            database.ResinLots.Add(expired);
            await database.SaveChangesAsync();
            using var refused = await PmsTestHost.SendVerifiedAsync(admin, HttpMethod.Post, $"/api/v1/production/printers/{id}/refill",
                new { lotId = expired.Id, swap = false });
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        }

        using var vat = await PmsTestHost.SendVerifiedAsync(admin, HttpMethod.Post, $"/api/v1/production/printers/{id}/replace-vat", new { });
        Assert.Equal(HttpStatusCode.OK, vat.StatusCode);
        Assert.Equal(0, (await vat.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("vatPrintCount").GetInt32());

        using var desk = await host.SignInAsAsync("frontdesk");
        using var denied = await PmsTestHost.SendVerifiedAsync(desk, HttpMethod.Put, "/api/v1/demo/simulator", new { speed = 60 });
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using var off = await PmsTestHost.SendVerifiedAsync(admin, HttpMethod.Put, "/api/v1/demo/simulator", new { speed = 60 });
        Assert.Equal(HttpStatusCode.NotFound, off.StatusCode);
    }

    [Fact]
    public async Task DesignGate_BlocksSetupUntilAClinicianApprovesTheSimulatedDesign()
    {
        var jobId = await OrderAsync(Id(7, 6), Id(10, 14));
        Guid requirementId;
        Guid version;
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
            var job = await database.PrintJobs.AsNoTracking().SingleAsync(row => row.Id == jobId);
            requirementId = job.FabricationRequirementId;
            version = job.Version;
            Assert.Equal(DesignStatus.Designing, (await database.FabricationRequirements.AsNoTracking()
                .SingleAsync(row => row.Id == requirementId)).Design);
        }

        using var admin = await host.SignInAsAsync("admin");
        using var early = await PmsTestHost.SendVerifiedAsync(admin, HttpMethod.Post, $"/api/v1/production/jobs/{jobId}/start-setup",
            new { version, reason = "" });
        Assert.Equal(HttpStatusCode.Conflict, early.StatusCode);
        Assert.Contains("design", await early.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        await using (var scope = host.Services.CreateAsyncScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
            var clock = new TestClock();
            var error = await new PrinterSimulation(database, clock, new SimulatorControl { Enabled = true },
                new Notifier(database, clock, [], NullLogger<Notifier>.Instance)).InjectAsync("design-ready", null, CancellationToken.None);
            Assert.Null(error);
        }

        var board = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/production/board?from={Uri.EscapeDataString(DateTimeOffset.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"))}&to={Uri.EscapeDataString(DateTimeOffset.UtcNow.AddDays(1).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"))}");
        var card = board.GetProperty("cases").EnumerateArray().First(item => item.GetProperty("requirementId").GetGuid() == requirementId);
        Assert.Equal("Review", card.GetProperty("design").GetString());
        var requirementVersion = card.GetProperty("requirementVersion").GetGuid();

        using var desk = await host.SignInAsAsync("frontdesk");
        using var forbidden = await PmsTestHost.SendVerifiedAsync(desk, HttpMethod.Post,
            $"/api/v1/production/requirements/{requirementId}/design", new { version = requirementVersion, approve = true });
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        using var provider = await host.SignInAsAsync("provider");
        var inbox = await provider.GetFromJsonAsync<JsonElement>("/api/v1/notifications");
        Assert.Contains(inbox.GetProperty("items").EnumerateArray(), item => item.GetProperty("kind").GetString() == "DesignReady");
        using var approved = await PmsTestHost.SendVerifiedAsync(provider, HttpMethod.Post,
            $"/api/v1/production/requirements/{requirementId}/design", new { version = requirementVersion, approve = true });
        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
        await using var check = host.Services.CreateAsyncScope();
        Assert.Equal(DesignStatus.Approved, (await check.ServiceProvider.GetRequiredService<PmsDbContext>().FabricationRequirements
            .AsNoTracking().SingleAsync(row => row.Id == requirementId)).Design);
    }

    [Fact]
    public async Task DesignOrders_KeepEveryRevision_AndAnyNewDesignNeedsItsOwnApproval()
    {
        var jobId = await OrderAsync(Id(7, 8), Id(10, 14));
        Guid requirementId;
        await using (var scope = host.Services.CreateAsyncScope())
            requirementId = (await scope.ServiceProvider.GetRequiredService<PmsDbContext>().PrintJobs.AsNoTracking()
                .SingleAsync(row => row.Id == jobId)).FabricationRequirementId;
        using var desk = await host.SignInAsAsync("frontdesk");
        using var provider = await host.SignInAsAsync("provider");
        var url = $"/api/v1/requirements/{requirementId}/designs";

        var first = await desk.GetFromJsonAsync<JsonElement>(url);
        Assert.Equal("AiStudio", first.GetProperty("revisions")[0].GetProperty("service").GetString());
        Assert.Equal(3, first.GetProperty("services").GetArrayLength());

        // Switch to Signature Design while the first design is still being made.
        var switched = await Send(desk, url, new { version = first.GetProperty("version").GetGuid(), service = "SignatureDesign", instructions = "Light contacts" });
        Assert.Equal("Replaced", switched.GetProperty("revisions")[1].GetProperty("status").GetString());
        Assert.Equal(2, switched.GetProperty("revisions")[0].GetProperty("number").GetInt32());

        await DesignReadyAsync();
        var ready = await desk.GetFromJsonAsync<JsonElement>(url);
        Assert.Equal("Ready", ready.GetProperty("revisions")[0].GetProperty("status").GetString());
        Assert.False(string.IsNullOrEmpty(ready.GetProperty("revisions")[0].GetProperty("summary").GetString()));

        // Send it back with a note: revision 3 carries the request.
        var decide = $"/api/v1/production/requirements/{requirementId}/design";
        await Send(provider, decide, new { version = ready.GetProperty("version").GetGuid(), approve = false, revision = 2, changes = "Open the distal contact" });
        await DesignReadyAsync();
        var third = await desk.GetFromJsonAsync<JsonElement>(url);
        Assert.Contains("Open the distal contact", third.GetProperty("revisions")[0].GetProperty("summary").GetString());
        Assert.Equal("ChangesRequested", third.GetProperty("revisions")[1].GetProperty("status").GetString());

        // Approving the revision the dentist saw earlier is refused; approving the current one works.
        using (var stale = await PmsTestHost.SendVerifiedAsync(provider, HttpMethod.Post, decide,
                   new { version = third.GetProperty("version").GetGuid(), approve = true, revision = 2 }))
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        await Send(provider, decide, new { version = third.GetProperty("version").GetGuid(), approve = true, revision = 3 });
        var approved = await desk.GetFromJsonAsync<JsonElement>(url);
        Assert.Equal("Approved", approved.GetProperty("design").GetString());

        // A new design after approval withdraws the approval.
        var changed = await Send(desk, url, new { version = approved.GetProperty("version").GetGuid(), service = "AiStudio", instructions = (string?)null });
        Assert.Equal("Designing", changed.GetProperty("design").GetString());
        Assert.Equal("Replaced", changed.GetProperty("revisions")[1].GetProperty("status").GetString());

        // Once printing has started, the design can't change.
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
            (await database.PrintJobs.SingleAsync(row => row.Id == jobId)).Status = PrintJobStatus.Printing;
            await database.SaveChangesAsync();
        }

        using var blocked = await PmsTestHost.SendVerifiedAsync(desk, HttpMethod.Post, url,
            new { version = changed.GetProperty("version").GetGuid(), service = "AiStudio" });
        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
    }

    private async Task DesignReadyAsync()
    {
        await using var scope = host.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
        var clock = new TestClock();
        Assert.Null(await new PrinterSimulation(database, clock, new SimulatorControl { Enabled = true },
            new Notifier(database, clock, [], NullLogger<Notifier>.Instance)).InjectAsync("design-ready", null, CancellationToken.None));
    }

    private static async Task<JsonElement> Send(HttpClient client, string url, object body)
    {
        using var response = await PmsTestHost.SendVerifiedAsync(client, HttpMethod.Post, url, body);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, text);
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    private sealed class Capture : INotificationChannel
    {
        public List<Notice> Sent { get; } = [];

        public Task SendAsync(Notice notice, CancellationToken token)
        {
            Sent.Add(notice);
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task FinishedPrint_NotifiesFrontDesk_AndOutsideChannelsNeverCarryPatientNames()
    {
        var (jobId, printerId, clock) = await StartPrintingAsync(Id(7, 5));
        var control = new SimulatorControl { Enabled = true, Speed = 1 };
        await Tick(clock, control);
        clock.Now = clock.Now.AddMinutes(600);
        await Tick(clock, control);

        using var desk = await host.SignInAsAsync("frontdesk");
        var list = await desk.GetFromJsonAsync<JsonElement>("/api/v1/notifications");
        var finished = list.GetProperty("items").EnumerateArray().First(item => item.GetProperty("kind").GetString() == "PrintFinished");
        Assert.True(list.GetProperty("unread").GetInt32() > 0);
        Assert.Contains("/production?case=", finished.GetProperty("link").GetString());

        using var read = await PmsTestHost.SendVerifiedAsync(desk, HttpMethod.Post,
            $"/api/v1/notifications/{finished.GetProperty("id").GetGuid()}/read", new { });
        Assert.Equal(HttpStatusCode.NoContent, read.StatusCode);
        using var other = await host.SignInAsAsync("provider");
        using var denied = await PmsTestHost.SendVerifiedAsync(other, HttpMethod.Post,
            $"/api/v1/notifications/{finished.GetProperty("id").GetGuid()}/read", new { });
        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);

        await using var scope = host.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
        var capture = new Capture();
        var notifier = new Notifier(database, clock, [capture], NullLogger<Notifier>.Instance);
        await notifier.PrintFailedAsync(jobId, "Test failure", CancellationToken.None);
        var sent = Assert.Single(capture.Sent);
        var patient = await (from job in database.PrintJobs
                             join requirement in database.FabricationRequirements on job.FabricationRequirementId equals requirement.Id
                             join item in database.TreatmentItems on requirement.TreatmentItemId equals item.Id
                             join plan in database.TreatmentPlans on item.PlanId equals plan.Id
                             join person in database.Patients on plan.PatientId equals person.Id
                             where job.Id == jobId
                             select person).SingleAsync();
        Assert.DoesNotContain(patient.FirstName, sent.External);
        Assert.DoesNotContain(patient.LastName, sent.External);
        Assert.Contains(patient.LastName, sent.Body);
    }

    private async Task<int> Tick(TestClock clock, SimulatorControl control)
    {
        await using var scope = host.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
        return await new PrinterSimulation(database, clock, control, new Notifier(database, clock, [], NullLogger<Notifier>.Instance)).TickAsync(CancellationToken.None);
    }

    private async Task<Printer> Read(Guid printerId)
    {
        await using var scope = host.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<PmsDbContext>().Printers.AsNoTracking().SingleAsync(item => item.Id == printerId);
    }

    private async Task<PrintJob> ReadJob(Guid jobId)
    {
        await using var scope = host.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<PmsDbContext>().PrintJobs.AsNoTracking().SingleAsync(item => item.Id == jobId);
    }

    private async Task SeedAsync()
    {
        await using var scope = host.Services.CreateAsyncScope();
        await DemoSeed.ApplyAsync(scope.ServiceProvider, PmsTestHost.Password, CancellationToken.None);
    }

    /// <summary>Orders an appliance and returns its print job.</summary>
    private async Task<Guid> OrderAsync(Guid patient, Guid catalog)
    {
        await SeedAsync();
        await using (var tidy = host.Services.CreateAsyncScope())
        {
            // The cases share a database, so free any printer an earlier case left occupied.
            var db = tidy.ServiceProvider.GetRequiredService<PmsDbContext>();
            foreach (var old in await db.PrintJobs.Where(row => row.ActualSetupAt != null && row.ActualReleaseAt == null).ToListAsync())
                old.ActualReleaseAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
        }

        using var provider = await host.SignInAsAsync("provider");
        using var desk = await host.SignInAsAsync("frontdesk");
        using var plan = await Post(provider, "/api/v1/treatment-plans", new { patientId = patient, name = "Synthetic appliance plan" });
        var planId = (await plan.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        using var item = await Post(provider, $"/api/v1/treatment-plans/{planId}/items", new { catalogId = catalog });
        item.EnsureSuccessStatusCode();
        var itemId = (await item.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        using var csrf = JsonDocument.Parse(await desk.GetStringAsync("/api/v1/auth/csrf"));
        using var upload = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/patients/{patient}/scans?fileName=sim.stl");
        upload.Headers.Add("X-CSRF-TOKEN", csrf.RootElement.GetProperty("token").GetString());
        upload.Content = new ByteArrayContent(Stl);
        upload.Content.Headers.ContentType = new("application/octet-stream");
        using var uploaded = await desk.SendAsync(upload);
        var scan = (await uploaded.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        using var planned = await Post(desk, "/api/v1/appliance-orders/plan", new { treatmentItemId = itemId, scanId = scan });
        var orderId = (await planned.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        using var confirmed = await Post(desk, $"/api/v1/appliance-orders/{orderId}/confirm", new { });
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
        var orders = await desk.GetFromJsonAsync<JsonElement>($"/api/v1/patients/{patient}/appliance-orders");
        return orders.EnumerateArray().Single().GetProperty("jobId").GetGuid();
    }

    /// <summary>Orders an appliance, then marks its print as running, as staff pressing Start printing would.</summary>
    private async Task<(Guid Job, Guid Printer, TestClock Clock)> StartPrintingAsync(Guid patient)
    {
        var jobId = await OrderAsync(patient, Id(10, 10));
        var clock = new TestClock();
        await using var scope = host.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
        var job = await database.PrintJobs.SingleAsync(row => row.Id == jobId);
        job.Status = PrintJobStatus.Printing;
        job.ActualSetupAt = clock.Now;
        job.ActualPrintAt = clock.Now;
        var printer = await database.Printers.SingleAsync(row => row.Id == job.PrinterId);
        printer.LoadedResinTag ??= "sports-guard-resin";
        printer.TankMl = 400;
        await database.SaveChangesAsync();
        return (jobId, printer.Id, clock);
    }

    private static Task<HttpResponseMessage> Post(HttpClient client, string path, object body) =>
        PmsTestHost.SendVerifiedAsync(client, HttpMethod.Post, path, body);

    private static Guid Id(int group, int number) => Guid.Parse($"da100000-0000-4000-8{group:x3}-{number:D12}");
}
