using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DentalPMS.Api.Features.ScanInbox;
using DentalPMS.Api.Features.Segmentation;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DentalPMS.Tests;

public sealed class SegmentationTests(PmsTestHost host) : IClassFixture<PmsTestHost>
{
    [Fact]
    public void Score_ComparesEachToothAndCatchesATeethNumberedOnePlaceOff()
    {
        // 10 triangles: gum, tooth 8 (4 triangles), tooth 9 (4 triangles), gum.
        byte[] expert = [0, 8, 8, 8, 8, 9, 9, 9, 9, 0];
        Assert.Equal(1.0, SegmentationScoring.Score(expert, expert)!.MeanToothDice);

        // The model finds both teeth but calls tooth 9 "10": the outline is right, the number is not.
        byte[] model = [0, 8, 8, 8, 8, 10, 10, 10, 10, 0];
        var score = SegmentationScoring.Score(expert, model)!;
        Assert.Equal(1.0, score.TeethVsGumDice);
        Assert.Equal(0.6, score.TrianglesCorrect);
        Assert.Equal(1.0, score.Teeth.Single(item => item.Tooth == 8).Dice);
        Assert.Equal(0.0, score.Teeth.Single(item => item.Tooth == 9).Dice);
        Assert.Equal(10, score.Teeth.Single(item => item.Tooth == 9).ModelCalledIt);
        Assert.Equal(Math.Round((1.0 + 0 + 0) / 3, 3), score.MeanToothDice);

        // Half of tooth 8 called gum.
        byte[] half = [0, 8, 8, 0, 0, 9, 9, 9, 9, 0];
        Assert.Equal(Math.Round(2.0 * 2 / (4 + 2), 3), SegmentationScoring.Score(expert, half)!.Teeth[0].Dice);

        Assert.Null(SegmentationScoring.Score(expert, [0, 8]));
    }

    [Fact]
    public async Task Client_SendsTheScanAndReadsTheLabels()
    {
        var handler = new StubHandler("""
            {"model":"iMeshSegNet (Teeth3DS checkpoint)","triangles":3,"simplifiedTriangles":3,"seconds":1.5,
             "inferenceSeconds":1.2,"heldOut":true,"fdi":[0,11,21]}
            """);
        var client = new SegmenterClient(new HttpClient(handler) { BaseAddress = new Uri("http://segmenter:8000") });
        var answer = await client.SegmentAsync([1, 2, 3], "obj", "upper", "ABCDEFGH_upper.obj", CancellationToken.None);

        Assert.Equal([0, 11, 21], answer.Fdi);
        Assert.True(answer.HeldOut);
        Assert.Equal("/segment", handler.Path);
        Assert.Contains("name=arch", handler.Body);
        Assert.Contains("ABCDEFGH_upper.obj", handler.Body);
    }

    [Fact]
    public async Task WithoutAServiceUrl_SegmentationIsOffAndSaysSo()
    {
        using var desk = await host.SignInAsAsync("frontdesk");
        var status = await desk.GetFromJsonAsync<JsonElement>("/api/v1/segmentation");
        Assert.False(status.GetProperty("enabled").GetBoolean());

        using var run = await PmsTestHost.SendVerifiedAsync(desk, HttpMethod.Post, $"/api/v1/scans/{Guid.NewGuid()}/segmentation");
        Assert.Equal(HttpStatusCode.BadRequest, run.StatusCode);
        Assert.Contains("not set up", await run.Content.ReadAsStringAsync());

        using var billing = await host.SignInAsAsync("billing");
        using var denied = await billing.GetAsync("/api/v1/segmentation");
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
    }

    [Fact]
    public async Task InboxScan_IsLabelledByTheModel_AndTheLabelsGoWithItOntoThePatientsRecord()
    {
        // A tiny OBJ with 3 triangles; the stand-in model calls them gum, FDI 11 (Universal 8) and FDI 21 (Universal 9).
        var obj = "v 0 0 0\nv 1 0 0\nv 0 1 0\nv 1 1 0\nv 2 1 0\nf 1 2 3\nf 2 4 3\nf 2 5 4\n"u8.ToArray();
        byte[] expert = [0, 8, 8];
        var handler = new StubHandler("""
            {"model":"iMeshSegNet (Teeth3DS checkpoint)","triangles":3,"simplifiedTriangles":3,"seconds":1.5,
             "inferenceSeconds":1.2,"heldOut":false,"fdi":[0,11,21]}
            """);

        await using var scope = host.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
        var patient = await database.Patients.AsNoTracking().FirstAsync(item => item.Active);
        var desk = DemoSeed.DemoId(1, 2);
        // An unclear name, so it waits for a person.
        var item = await ScanInboxEndpoints.ReceiveCoreAsync(database, DateTimeOffset.UtcNow, "ScanOS", $"seg-{Guid.NewGuid():N}",
            "Chair 1 scanner", "Someone Unknown", null, "upper", "scan.obj", "obj", obj, expert, DateTimeOffset.UtcNow, desk,
            CancellationToken.None);
        Assert.Equal(InboxStatus.Waiting, item.Status);

        var segmentation = new SegmentationService(database,
            new SegmenterClient(new HttpClient(handler) { BaseAddress = new Uri("http://segmenter:8000") }), TimeProvider.System);
        var worker = new InboxSegmentationWorker(scope.ServiceProvider.GetRequiredService<IServiceScopeFactory>(),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<InboxSegmentationWorker>.Instance);
        var services = new ServiceCollection().AddSingleton(database).AddSingleton(segmentation).BuildServiceProvider();
        // The worker takes one scan per pass, oldest first; other demo scans may be ahead of this one.
        for (var pass = 0; pass < 10 && !await database.ScanSegmentations.AnyAsync(row => row.SubjectId == item.Id); pass++)
            await worker.RunOnceAsync(services, CancellationToken.None);
        var labelled = await database.ScanSegmentations.AsNoTracking().SingleAsync(row => row.SubjectId == item.Id);
        Assert.Equal([0, 8, 9], labelled.ToothMap);
        Assert.Equal(expert, labelled.ReferenceToothMap);

        // Filed by the front desk: the patient's scan picks teeth by the model's labels, scored against the expert's.
        using var client = await host.SignInAsAsync("frontdesk");
        var version = await database.ScanInboxItems.AsNoTracking().Where(row => row.Id == item.Id).Select(row => row.Version).SingleAsync();
        using var filed = await PmsTestHost.SendVerifiedAsync(client, HttpMethod.Post, $"/api/v1/scan-inbox/{item.Id}/file",
            new { patientId = patient.Id, expectedVersion = version });
        Assert.True(filed.IsSuccessStatusCode, await filed.Content.ReadAsStringAsync());
        var scanId = await database.ScanInboxItems.AsNoTracking().Where(row => row.Id == item.Id).Select(row => row.FiledScanId).SingleAsync();
        var onRecord = await client.GetByteArrayAsync($"/api/v1/scans/{scanId}/teeth");
        Assert.Equal([0, 8, 9], onRecord);
        var summary = await client.GetFromJsonAsync<JsonElement>($"/api/v1/scans/{scanId}/segmentation");
        Assert.True(summary.GetProperty("labelsOnRecord").GetBoolean());
        Assert.Equal(1.0, summary.GetProperty("score").GetProperty("teethVsGumDice").GetDouble());
        Assert.Equal(expert, await client.GetByteArrayAsync($"/api/v1/scans/{scanId}/segmentation/reference"));

        // Passing the labels on again changes nothing.
        await segmentation.ApplyToFiledScanAsync(item.Id, CancellationToken.None);
        Assert.Equal(1, await database.ScanSegmentations.CountAsync(row => row.SubjectId == scanId));
    }

    [Fact]
    public async Task ATimeout_DoesNotStopTheWorker_AndAScanThatKeepsTimingOutIsLeftUnlabelled()
    {
        await using var scope = host.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
        // Only this scan: the worker always takes the oldest one first.
        await database.ScanInboxItems.Where(item => item.Status == InboxStatus.Waiting).ExecuteDeleteAsync();
        var obj = "v 0 0 0\nv 1 0 0\nv 0 1 0\nf 1 2 3\n"u8.ToArray();
        await ScanInboxEndpoints.ReceiveCoreAsync(database, DateTimeOffset.UtcNow.AddDays(-9), "ScanOS", $"slow-{Guid.NewGuid():N}",
            "Chair 1 scanner", "Someone Unknown", null, "upper", "slow.obj", "obj", obj, null, DateTimeOffset.UtcNow, DemoSeed.DemoId(1, 2),
            CancellationToken.None);
        var handler = new HangingHandler();
        var segmentation = new SegmentationService(database, new SegmenterClient(new HttpClient(handler)
        {
            BaseAddress = new Uri("http://segmenter:8000"),
            Timeout = TimeSpan.FromMilliseconds(100)
        }), TimeProvider.System);
        await using var services = new ServiceCollection().AddSingleton(database).AddSingleton(segmentation).BuildServiceProvider();
        using var worker = new InboxSegmentationWorker(services.GetRequiredService<IServiceScopeFactory>(),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<InboxSegmentationWorker>.Instance);

        // An error that ends ExecuteTask is what stops the app, so it has to be running still after the timeout.
        await worker.StartAsync(CancellationToken.None);
        for (var wait = 0; wait < 100 && handler.Slow == 0; wait++) await Task.Delay(100);
        await Task.Delay(500);
        Assert.Equal(1, handler.Slow);
        Assert.False(worker.ExecuteTask!.IsCompleted);
        await worker.StopAsync(CancellationToken.None);

        for (var pass = 0; pass < 5; pass++) await worker.RunOnceAsync(services, CancellationToken.None);
        Assert.Equal(3, handler.Slow);
    }

    /// <summary>A service that never answers, until the client gives up.</summary>
    private sealed class HangingHandler : HttpMessageHandler
    {
        public int Slow { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            if ((await request.Content!.ReadAsStringAsync(token)).Contains("slow.obj")) Slow++;
            await Task.Delay(Timeout.Infinite, token);
            throw new InvalidOperationException();
        }
    }

    private sealed class StubHandler(string json) : HttpMessageHandler
    {
        public string? Path { get; private set; }
        public string Body { get; private set; } = "";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Path = request.RequestUri?.AbsolutePath;
            Body = await request.Content!.ReadAsStringAsync(token);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json") };
        }
    }
}
