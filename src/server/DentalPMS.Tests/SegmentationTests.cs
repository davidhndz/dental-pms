using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DentalPMS.Api.Features.Segmentation;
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
