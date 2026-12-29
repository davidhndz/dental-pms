using DentalPMS.Api.Features.Manufacturing;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DentalPMS.Tests;

public sealed class ApplianceOrderTests(PmsTestHost host) : IClassFixture<PmsTestHost>
{
    private static readonly byte[] Stl = Encoding.ASCII.GetBytes("solid synthetic\nendsolid synthetic\n");

    [Fact]
    public async Task Plan_IsReadOnly_AndSuggestsABookableFittingAfterTheAppliancesIsReady()
    {
        await SeedAsync();
        using var provider = await host.SignInAsAsync("provider");
        using var desk = await host.SignInAsAsync("frontdesk");
        var patient = Id(7, 6);
        var item = await ProposeAsync(provider, patient, Id(10, 7));
        var scan = await UploadAsync(desk, patient, "guard.stl", Stl);
        var reservationsBefore = await ReservationCountAsync();

        var first = await PlanAsync(desk, item, scan);
        var second = await PlanAsync(desk, item, scan);

        Assert.Equal(first.GetProperty("revision").GetInt64(), second.GetProperty("revision").GetInt64());
        Assert.Equal(reservationsBefore, await ReservationCountAsync());
        Assert.Equal(JsonValueKind.Null, first.GetProperty("risk").ValueKind);
        var production = first.GetProperty("production");
        var ready = production.GetProperty("ready").GetDateTimeOffset();
        Assert.True(ready > production.GetProperty("start").GetDateTimeOffset());
        Assert.Equal(4, production.GetProperty("stages").GetArrayLength());
        var fitting = first.GetProperty("delivery")[0];
        Assert.True(fitting.GetProperty("start").GetDateTimeOffset() >= ready.AddMinutes(60));

        using var booked = await PostAsync(desk, "/api/v1/appointments", new
        {
            patientId = patient,
            providerId = fitting.GetProperty("providerId").GetGuid(),
            operatoryId = fitting.GetProperty("operatoryId").GetGuid(),
            appointmentTypeId = Id(9, 4),
            scheduledStart = fitting.GetProperty("start").GetDateTimeOffset().ToString("O")
        });
        Assert.Equal(HttpStatusCode.Created, booked.StatusCode);
    }

    [Fact]
    public async Task Plan_ForEverySeededApplianceFindsAFeasiblePrintOnTheSeededEquipment()
    {
        await SeedAsync();
        using var provider = await host.SignInAsAsync("provider");
        using var desk = await host.SignInAsAsync("frontdesk");
        var patient = Id(7, 7);
        var scan = await UploadAsync(desk, patient, "any.stl", Stl);
        var catalog = await desk.GetFromJsonAsync<JsonElement>("/api/v1/appliances");
        Assert.True(catalog.GetArrayLength() >= 8);
        foreach (var appliance in catalog.EnumerateArray())
        {
            var item = await ProposeAsync(provider, patient, appliance.GetProperty("id").GetGuid());
            var plan = await PlanAsync(desk, item, scan);
            Assert.True(plan.GetProperty("production").ValueKind == JsonValueKind.Object,
                $"{appliance.GetProperty("name").GetString()}: {plan.GetProperty("risk").GetString()}");
            Assert.True(plan.GetProperty("delivery").GetArrayLength() > 0);
        }
    }

    [Fact]
    public async Task Plan_ReportsALateFittingWhenNeededByCannotBeMet_AndNoPrinterWhenNoneIsCompatible()
    {
        await SeedAsync();
        using var provider = await host.SignInAsAsync("provider");
        using var desk = await host.SignInAsAsync("frontdesk");
        var patient = Id(7, 8);
        var scan = await UploadAsync(desk, patient, "rush.stl", Stl);
        var item = await ProposeAsync(provider, patient, Id(10, 7));
        var late = await PlanAsync(desk, item, scan, DateTimeOffset.UtcNow.AddHours(1));
        Assert.Contains("needed-by", late.GetProperty("risk").GetString());
        Assert.Equal(JsonValueKind.Object, late.GetProperty("production").ValueKind);

        await using var scope = host.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
        var profile = await database.ApplianceProfiles.SingleAsync(row => row.Id == Id(10, 14));
        var original = profile.CompatibilityTag;
        profile.CompatibilityTag = "no-printer-has-this-tag";
        await database.SaveChangesAsync();
        try
        {
            var guide = await ProposeAsync(provider, patient, Id(10, 14));
            var blocked = await PlanAsync(desk, guide, scan);
            Assert.Equal(JsonValueKind.Null, blocked.GetProperty("production").ValueKind);
            Assert.Contains("No compatible active printer", blocked.GetProperty("risk").GetString());
        }
        finally
        {
            profile.CompatibilityTag = original;
            await database.SaveChangesAsync();
        }
    }

    [Fact]
    public async Task Plan_ChecksResin_AndConfirmKeepsTheExtraTimeForASwap()
    {
        await SeedAsync();
        using var provider = await host.SignInAsAsync("provider");
        using var desk = await host.SignInAsAsync("frontdesk");
        var patient = Id(7, 9);
        var scan = await UploadAsync(desk, patient, "resin.stl", Stl);
        var item = await ProposeAsync(provider, patient, Id(10, 7));

        await using var scope = host.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
        var tanks = await database.Printers.AsNoTracking().ToDictionaryAsync(row => row.Id, row => row.TankMl);
        var bottles = await database.ResinLots.AsNoTracking().ToDictionaryAsync(row => row.Id, row => row.RemainingMl);
        try
        {
            await database.Printers.ExecuteUpdateAsync(set => set.SetProperty(row => row.TankMl, 0m));
            await database.ResinLots.ExecuteUpdateAsync(set => set.SetProperty(row => row.RemainingMl, 0m));
            var empty = await PlanAsync(desk, item, scan);
            Assert.Equal(JsonValueKind.Null, empty.GetProperty("production").ValueKind);
            Assert.Contains("Not enough", empty.GetProperty("risk").GetString());

            // A bottle on the shelf makes it possible again, with 15 extra setup minutes to load it.
            await database.ResinLots.ExecuteUpdateAsync(set => set.SetProperty(row => row.RemainingMl, 500m));
            var swap = await PlanAsync(desk, item, scan);
            Assert.Contains("resin refill or swap", swap.GetProperty("summary").GetString());
            using var confirmed = await PostAsync(desk, $"/api/v1/appliance-orders/{swap.GetProperty("id").GetGuid()}/confirm", new { });
            Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
            var order = await confirmed.Content.ReadFromJsonAsync<JsonElement>();
            var jobId = order.GetProperty("jobId").GetGuid();
            var job = await database.PrintJobs.AsNoTracking().SingleAsync(row => row.Id == jobId);
            Assert.Equal(25, job.SetupMinutes);
            Assert.Equal(15, job.ResinSwapMinutes);
            Assert.Equal(order.GetProperty("readyAt").GetDateTimeOffset(), job.PredictedReadyAt);
        }
        finally
        {
            foreach (var (id, ml) in tanks) await database.Printers.Where(row => row.Id == id).ExecuteUpdateAsync(set => set.SetProperty(row => row.TankMl, ml));
            foreach (var (id, ml) in bottles) await database.ResinLots.Where(row => row.Id == id).ExecuteUpdateAsync(set => set.SetProperty(row => row.RemainingMl, ml));
        }
    }

    [Fact]
    public async Task Scan_RejectsWrongFilesAndAnotherPatientsScan()
    {
        await SeedAsync();
        using var provider = await host.SignInAsAsync("provider");
        using var desk = await host.SignInAsAsync("frontdesk");
        var patient = Id(7, 9);
        foreach (var (name, content) in new (string, byte[])[]
        {
            ("notes.txt", Stl), ("fake.stl", Encoding.ASCII.GetBytes("not a mesh")), ("empty.stl", []),
            ("binary.obj", [0, 1, 2, 3])
        })
        {
            using var rejected = await SendUploadAsync(desk, patient, name, content);
            Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        }

        using var ok = await SendUploadAsync(desk, patient, "mesh.ply", Encoding.ASCII.GetBytes("ply\nformat ascii 1.0\n"));
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var item = await ProposeAsync(provider, patient, Id(10, 7));
        var foreign = await UploadAsync(desk, Id(7, 10), "other.stl", Stl);
        using var plan = await PostAsync(desk, "/api/v1/appliance-orders/plan", new { treatmentItemId = item, scanId = foreign });
        Assert.Equal(HttpStatusCode.BadRequest, plan.StatusCode);
    }

    [Fact]
    public async Task Confirm_CreatesAcceptanceOrderProductionAndFittingTogether()
    {
        await SeedAsync();
        using var provider = await host.SignInAsAsync("provider");
        using var desk = await host.SignInAsAsync("frontdesk");
        var patient = Id(7, 1);
        var item = await ProposeAsync(provider, patient, Id(10, 7));
        var scan = await UploadAsync(desk, patient, "guard.stl", Stl);
        var plan = await PlanAsync(desk, item, scan);

        using var confirmed = await PostAsync(desk, $"/api/v1/appliance-orders/{plan.GetProperty("id").GetGuid()}/confirm", new { });
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
        var result = await confirmed.Content.ReadFromJsonAsync<JsonElement>();

        await using var scope = host.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
        var treatment = await database.TreatmentItems.SingleAsync(row => row.Id == item);
        Assert.Equal(DentalPMS.Api.Features.Treatments.TreatmentStatus.Scheduled, treatment.Status);
        var requirement = await database.FabricationRequirements.SingleAsync(row => row.TreatmentItemId == item);
        Assert.Equal(scan, requirement.ScanId);
        Assert.NotNull(requirement.InputReadyAt);
        Assert.Equal(result.GetProperty("appointmentId").GetGuid(), requirement.DeliveryAppointmentId);
        var job = await database.PrintJobs.SingleAsync(row => row.FabricationRequirementId == requirement.Id);
        Assert.Equal(DentalPMS.Api.Features.Manufacturing.PrintJobStatus.Scheduled, job.Status);
        Assert.Equal(plan.GetProperty("production").GetProperty("ready").GetDateTimeOffset(), job.PredictedReadyAt);
        Assert.Equal(5, await database.Reservations.CountAsync(row => row.PrintJobId == job.Id || (row.ProductionTaskId != null &&
            database.ProductionTasks.Any(task => task.Id == row.ProductionTaskId && task.PrintJobId == job.Id))));

        using var replay = await PostAsync(desk, $"/api/v1/appliance-orders/{plan.GetProperty("id").GetGuid()}/confirm", new { });
        Assert.Equal(HttpStatusCode.Conflict, replay.StatusCode);
    }

    [Fact]
    public async Task Confirm_SucceedsWhenUnrelatedProductionWorkChangedAfterPlanning()
    {
        await SeedAsync();
        using var provider = await host.SignInAsAsync("provider");
        using var desk = await host.SignInAsAsync("frontdesk");
        var patient = Id(7, 11);
        var item = await ProposeAsync(provider, patient, Id(10, 7));
        var scan = await UploadAsync(desk, patient, "guard.stl", Stl);
        var plan = await PlanAsync(desk, item, scan);
        await using (var scope = host.Services.CreateAsyncScope())
        {
            // Stands in for the printers moving on: anything touching print jobs advances the revision.
            var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
            await database.Database.ExecuteSqlRawAsync("UPDATE scheduling_revision SET revision = revision + 1 WHERE id = 1");
        }

        using var confirmed = await PostAsync(desk, $"/api/v1/appliance-orders/{plan.GetProperty("id").GetGuid()}/confirm", new { });
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
    }

    [Fact]
    public async Task Confirm_RollsBackEverythingWhenTheFittingIsTakenAfterPlanning_AndReplanningMovesTheFitting()
    {
        await SeedAsync();
        using var provider = await host.SignInAsAsync("provider");
        using var desk = await host.SignInAsAsync("frontdesk");
        var patient = Id(7, 2);
        var item = await ProposeAsync(provider, patient, Id(10, 7));
        var scan = await UploadAsync(desk, patient, "guard.stl", Stl);
        var plan = await PlanAsync(desk, item, scan);
        var fitting = plan.GetProperty("delivery")[0];
        using var taken = await PostAsync(desk, "/api/v1/appointments", new
        {
            patientId = Id(7, 3),
            providerId = fitting.GetProperty("providerId").GetGuid(),
            operatoryId = fitting.GetProperty("operatoryId").GetGuid(),
            appointmentTypeId = Id(9, 4),
            scheduledStart = fitting.GetProperty("start").GetDateTimeOffset().ToString("O")
        });
        Assert.Equal(HttpStatusCode.Created, taken.StatusCode);
        var jobsBefore = await CountAsync(database => database.PrintJobs.CountAsync());
        var reservationsBefore = await ReservationCountAsync();

        using var confirmed = await PostAsync(desk, $"/api/v1/appliance-orders/{plan.GetProperty("id").GetGuid()}/confirm", new { });

        Assert.Equal(HttpStatusCode.Conflict, confirmed.StatusCode);
        Assert.Equal("STALE_PROPOSAL", (await confirmed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        Assert.Equal(jobsBefore, await CountAsync(database => database.PrintJobs.CountAsync()));
        Assert.Equal(reservationsBefore, await ReservationCountAsync());
        Assert.Equal(0, await CountAsync(database => database.FabricationRequirements.CountAsync(row => row.TreatmentItemId == item)));
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var status = (await scope.ServiceProvider.GetRequiredService<PmsDbContext>().TreatmentItems.SingleAsync(row => row.Id == item)).Status;
            Assert.Equal(DentalPMS.Api.Features.Treatments.TreatmentStatus.Proposed, status);
        }

        var replanned = await PlanAsync(desk, item, scan);
        Assert.NotEqual(fitting.GetProperty("start").GetDateTimeOffset(), replanned.GetProperty("delivery")[0].GetProperty("start").GetDateTimeOffset());
        using var retry = await PostAsync(desk, $"/api/v1/appliance-orders/{replanned.GetProperty("id").GetGuid()}/confirm", new { });
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
    }

    [Fact]
    public async Task Confirm_RequiresAcknowledgingARisk_AndTwoConcurrentConfirmsCommitOnce()
    {
        await SeedAsync();
        using var provider = await host.SignInAsAsync("provider");
        using var desk = await host.SignInAsAsync("frontdesk");
        using var other = await host.SignInAsAsync("frontdesk");
        var patient = Id(7, 4);
        var item = await ProposeAsync(provider, patient, Id(10, 7));
        var scan = await UploadAsync(desk, patient, "guard.stl", Stl);
        var late = await PlanAsync(desk, item, scan, DateTimeOffset.UtcNow.AddHours(1));
        var path = $"/api/v1/appliance-orders/{late.GetProperty("id").GetGuid()}/confirm";

        using var unacknowledged = await PostAsync(desk, path, new { acceptRisk = false });
        Assert.Equal(HttpStatusCode.BadRequest, unacknowledged.StatusCode);

        var results = await Task.WhenAll(PostAsync(desk, path, new { acceptRisk = true }), PostAsync(desk, path, new { acceptRisk = true }));
        Assert.Single(results, response => response.StatusCode == HttpStatusCode.OK);
        Assert.Single(results, response => response.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal(1, await CountAsync(database => database.FabricationRequirements.CountAsync(row => row.TreatmentItemId == item)));
    }

    [Fact]
    public async Task Reprint_AfterACancelledAttemptQueuesAndPlansTheNextAttempt_AndTheOrderTrackerShowsEachStage()
    {
        await SeedAsync();
        using var provider = await host.SignInAsAsync("provider");
        using var desk = await host.SignInAsAsync("frontdesk");
        var patient = Id(7, 5);
        var item = await ProposeAsync(provider, patient, Id(10, 11));
        var scan = await UploadAsync(desk, patient, "retainer.stl", Stl);
        var plan = await PlanAsync(desk, item, scan);
        using var confirmed = await PostAsync(desk, $"/api/v1/appliance-orders/{plan.GetProperty("id").GetGuid()}/confirm", new { });
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);

        var orders = await desk.GetFromJsonAsync<JsonElement>($"/api/v1/patients/{patient}/appliance-orders");
        var order = orders.EnumerateArray().Single();
        Assert.Equal("Planned", order.GetProperty("stage").GetString());
        Assert.Equal(JsonValueKind.String, order.GetProperty("fittingStart").ValueKind);

        using var cancelled = await PostAsync(desk, $"/api/v1/production/jobs/{order.GetProperty("jobId").GetGuid()}/cancel",
            new { version = order.GetProperty("jobVersion").GetGuid(), reason = "Synthetic resin shortage" });
        Assert.Equal(HttpStatusCode.OK, cancelled.StatusCode);
        order = (await desk.GetFromJsonAsync<JsonElement>($"/api/v1/patients/{patient}/appliance-orders")).EnumerateArray().Single();
        Assert.True(order.GetProperty("needsReprint").GetBoolean());

        using var reprint = await PostAsync(desk, $"/api/v1/production/jobs/{order.GetProperty("jobId").GetGuid()}/reprint",
            new { version = order.GetProperty("jobVersion").GetGuid() });
        Assert.Equal(HttpStatusCode.OK, reprint.StatusCode);
        var result = await reprint.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(result.GetProperty("scheduled").GetBoolean(), result.GetProperty("reason").GetString());
        order = (await desk.GetFromJsonAsync<JsonElement>($"/api/v1/patients/{patient}/appliance-orders")).EnumerateArray().Single();
        Assert.Equal("Planned", order.GetProperty("stage").GetString());
        Assert.False(order.GetProperty("needsReprint").GetBoolean());

        using var again = await PostAsync(desk, $"/api/v1/production/jobs/{order.GetProperty("jobId").GetGuid()}/reprint",
            new { version = order.GetProperty("jobVersion").GetGuid() });
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
    }

    [Fact]
    public async Task ApplianceProfile_CanOnlyBeEditedByAnAdministratorWithValidDurations()
    {
        await SeedAsync();
        using var admin = await host.SignInAsAsync("admin");
        using var desk = await host.SignInAsAsync("frontdesk");
        var catalog = await admin.GetFromJsonAsync<JsonElement>("/api/v1/appliances");
        var model = catalog.EnumerateArray().Single(row => row.GetProperty("name").GetString() == "Study or ortho model");
        object Body(Guid version, int print) => new
        {
            version,
            material = "Model resin",
            compatibilityTag = "model-resin",
            setupMinutes = 10,
            printMinutes = print,
            unloadMinutes = 5,
            postProcessMinutes = 15,
            deliveryBufferMinutes = 60
        };
        var path = $"/api/v1/appliances/{model.GetProperty("id").GetGuid()}";
        var version = model.GetProperty("version").GetGuid();

        using var denied = await PmsTestHost.SendVerifiedAsync(desk, HttpMethod.Put, path, Body(version, 40));
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using var invalid = await PmsTestHost.SendVerifiedAsync(admin, HttpMethod.Put, path, Body(version, 0));
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var saved = await PmsTestHost.SendVerifiedAsync(admin, HttpMethod.Put, path, Body(version, 40));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        using var stale = await PmsTestHost.SendVerifiedAsync(admin, HttpMethod.Put, path, Body(version, 41));
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
    }

    [Fact]
    public async Task Board_ListsOwedAppliancesByStage_AndDrawsOrderedJobsOnThePrinterCalendar()
    {
        await SeedAsync();
        using var provider = await host.SignInAsAsync("provider");
        using var desk = await host.SignInAsAsync("frontdesk");
        var patient = Id(7, 6);
        var item = await ProposeAsync(provider, patient, Id(10, 10));
        var from = Uri.EscapeDataString(DateTimeOffset.UtcNow.AddDays(-1).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"));
        var to = Uri.EscapeDataString(DateTimeOffset.UtcNow.AddDays(7).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"));
        var url = $"/api/v1/production/board?from={from}&to={to}";

        var board = await desk.GetFromJsonAsync<JsonElement>(url);
        var owed = board.GetProperty("cases").EnumerateArray().Single(row => row.GetProperty("id").GetGuid() == item);
        Assert.Equal("NeedsOrder", owed.GetProperty("stage").GetString());
        Assert.Equal(0, owed.GetProperty("progress").GetInt32());

        var scan = await UploadAsync(desk, patient, "sport.stl", Stl);
        var plan = await PlanAsync(desk, item, scan);
        using var confirmed = await PostAsync(desk, $"/api/v1/appliance-orders/{plan.GetProperty("id").GetGuid()}/confirm", new { });
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);

        board = await desk.GetFromJsonAsync<JsonElement>(url);
        var ordered = board.GetProperty("cases").EnumerateArray().Single(row => row.GetProperty("id").GetGuid() == item);
        Assert.Equal("Scheduled", ordered.GetProperty("stage").GetString());
        Assert.Equal("start-setup", ordered.GetProperty("next").GetProperty("action").GetString());
        Assert.Equal(JsonValueKind.String, ordered.GetProperty("fittingStart").ValueKind);
        Assert.Equal("sport.stl", ordered.GetProperty("scanName").GetString());
        var kinds = board.GetProperty("printers").EnumerateArray()
            .SelectMany(lane => lane.GetProperty("blocks").EnumerateArray())
            .Where(block => block.GetProperty("caseId").GetGuid() == item)
            .Select(block => block.GetProperty("kind").GetString()).ToArray();
        Assert.Equal(new[] { "Setup", "Print", "Wash and cure" }, kinds.Select(kind => kind!));
    }

    [Theory]
    [InlineData(PrintJobStatus.Scheduled, "Scheduled")]
    [InlineData(PrintJobStatus.Printing, "Printing")]
    [InlineData(PrintJobStatus.AwaitingUnload, "Printing")]
    [InlineData(PrintJobStatus.PostProcessing, "Finishing")]
    [InlineData(PrintJobStatus.Failed, "Failed")]
    public void StageOf_UsesOfficeWords_AndProgressNeverFallsWhenTheStageAdvances(PrintJobStatus status, string expected)
    {
        var now = DateTimeOffset.UtcNow;
        var requirement = new FabricationRequirement { CompatibilityTag = "x" };
        var job = new PrintJob
        {
            Status = status,
            SetupMinutes = 10,
            PrintMinutes = 60,
            UnloadMinutes = 10,
            PostProcessMinutes = 20,
            PlannedStart = now.AddMinutes(-30),
            ActualSetupAt = now.AddMinutes(-30)
        };
        Assert.Equal(expected, ProductionBoard.StageOf(requirement, job, false));
        Assert.Equal("Ready", ProductionBoard.StageOf(requirement, new PrintJob { Status = PrintJobStatus.Ready }, false));
        Assert.Equal("Fitted", ProductionBoard.StageOf(requirement, new PrintJob { Status = PrintJobStatus.Ready }, true));
        Assert.Equal("NeedsOrder", ProductionBoard.StageOf(null, null, false));

        var stages = new[] { "Printing", "Finishing" };
        var progress = stages.Select(stage => ProductionBoard.Progress(stage, job, null, 100, now)).ToArray();
        Assert.Equal(progress.OrderBy(value => value), progress);
        Assert.All(progress, value => Assert.InRange(value, 0, 99));
        Assert.Equal(100, ProductionBoard.Progress("Ready", job, null, 100, now));
    }

    private async Task<int> CountAsync(Func<PmsDbContext, Task<int>> query)
    {
        await using var scope = host.Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<PmsDbContext>());
    }

    private async Task SeedAsync()
    {
        await using var scope = host.Services.CreateAsyncScope();
        await DemoSeed.ApplyAsync(scope.ServiceProvider, PmsTestHost.Password, CancellationToken.None);
    }

    private async Task<int> ReservationCountAsync()
    {
        await using var scope = host.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<PmsDbContext>().Reservations.CountAsync();
    }

    private static async Task<Guid> ProposeAsync(HttpClient provider, Guid patient, Guid catalog)
    {
        using var plan = await PostAsync(provider, "/api/v1/treatment-plans", new { patientId = patient, name = "Synthetic appliance plan" });
        var planId = (await plan.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        using var item = await PostAsync(provider, $"/api/v1/treatment-plans/{planId}/items", new { catalogId = catalog });
        item.EnsureSuccessStatusCode();
        return (await item.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task Scans_AreStoredCompressed_AndDownloadTheSameEitherWay()
    {
        await SeedAsync();
        using var desk = await host.SignInAsAsync("frontdesk");
        var patient = Id(7, 12);
        var text = new System.Text.StringBuilder("solid ascii\n");
        for (var facet = 0; facet < 400; facet++)
            text.Append($"facet normal 0 0 1\n outer loop\n  vertex {facet} 0 0\n  vertex {facet} 1 0\n  vertex {facet} 0 1\n endloop\nendfacet\n");
        var original = System.Text.Encoding.ASCII.GetBytes(text.Append("endsolid ascii\n").ToString());
        var id = await UploadAsync(desk, patient, "ascii.stl", original);

        await using (var scope = host.Services.CreateAsyncScope())
        {
            var stored = await scope.ServiceProvider.GetRequiredService<PmsDbContext>().PatientScans.AsNoTracking().SingleAsync(item => item.Id == id);
            Assert.True(stored.Compressed);
            Assert.True(stored.Content.Length < original.Length / 3);
            Assert.Equal(original.Length, stored.SizeBytes);
        }

        // The test client doesn't unpack gzip, so the plain request must come back already unpacked.
        Assert.Equal(original, await desk.GetByteArrayAsync($"/api/v1/scans/{id}"));
        using var gzipRequest = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/scans/{id}");
        gzipRequest.Headers.AcceptEncoding.ParseAdd("gzip");
        using var gzipped = await desk.SendAsync(gzipRequest);
        Assert.Equal("gzip", Assert.Single(gzipped.Content.Headers.ContentEncoding));
        await using var unpacked = new System.IO.Compression.GZipStream(await gzipped.Content.ReadAsStreamAsync(),
            System.IO.Compression.CompressionMode.Decompress);
        using var copy = new MemoryStream();
        await unpacked.CopyToAsync(copy);
        Assert.Equal(original, copy.ToArray());
    }

    private static async Task<Guid> UploadAsync(HttpClient client, Guid patient, string name, byte[] content)
    {
        using var response = await SendUploadAsync(client, patient, name, content);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private static async Task<HttpResponseMessage> SendUploadAsync(HttpClient client, Guid patient, string name, byte[] content)
    {
        using var csrf = JsonDocument.Parse(await client.GetStringAsync("/api/v1/auth/csrf"));
        using var request = new HttpRequestMessage(HttpMethod.Post,
            $"/api/v1/patients/{patient}/scans?fileName={Uri.EscapeDataString(name)}");
        request.Headers.Add("X-CSRF-TOKEN", csrf.RootElement.GetProperty("token").GetString());
        request.Content = new ByteArrayContent(content);
        request.Content.Headers.ContentType = new("application/octet-stream");
        return await client.SendAsync(request);
    }

    private static async Task<JsonElement> PlanAsync(HttpClient client, Guid item, Guid scan, DateTimeOffset? neededBy = null)
    {
        using var response = await PostAsync(client, "/api/v1/appliance-orders/plan", new
        {
            treatmentItemId = item,
            scanId = scan,
            neededBy = neededBy?.ToString("O")
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, string path, object body) =>
        PmsTestHost.SendVerifiedAsync(client, HttpMethod.Post, path, body);

    private static Guid Id(int group, int number) => Guid.Parse($"da100000-0000-4000-8{group:x3}-{number:D12}");
}
