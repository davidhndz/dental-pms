using DentalPMS.Api.Infrastructure.Persistence;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using DentalPMS.Api.Features.Imaging;
using Xunit;

namespace DentalPMS.Tests;

public sealed class ClinicalImageTests(PmsTestHost host) : IClassFixture<PmsTestHost>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    // Just the PNG signature and a few bytes: the server judges the type by the first bytes.
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 1, 2, 3];

    [Fact]
    public async Task Upload_TagsTeeth_FiltersByTooth_AndServesTheSameBytes()
    {
        using var desk = await host.SignInAsAsync("frontdesk");
        var patient = Id(7, 4);
        using var uploaded = await UploadAsync(desk, patient, "bw-right.png", Png, "kind=bitewing&teeth=30,3,2");
        Assert.Equal(HttpStatusCode.Created, uploaded.StatusCode);
        var image = (await uploaded.Content.ReadFromJsonAsync<ClinicalImageResponse>(Json))!;
        Assert.Equal([2, 3, 30], image.Teeth);
        Assert.Equal(ClinicalImageKind.Bitewing, image.Kind);

        using (var text = await UploadAsync(desk, patient, "notes.png", "hello"u8.ToArray(), "kind=photo"))
            Assert.Equal(HttpStatusCode.BadRequest, text.StatusCode);
        using (var badTooth = await UploadAsync(desk, patient, "x.png", Png, "kind=periapical&teeth=40"))
            Assert.Equal(HttpStatusCode.BadRequest, badTooth.StatusCode);
        var future = Uri.EscapeDataString(DateTimeOffset.UtcNow.AddDays(2).ToString("O"));
        using (var later = await UploadAsync(desk, patient, "x.png", Png, $"kind=photo&takenAt={future}"))
            Assert.Equal(HttpStatusCode.BadRequest, later.StatusCode);

        var forTooth30 = await desk.GetFromJsonAsync<List<ClinicalImageResponse>>($"/api/v1/patients/{patient}/images?tooth=30", Json);
        Assert.Contains(forTooth30!, item => item.Id == image.Id);
        var forTooth10 = await desk.GetFromJsonAsync<List<ClinicalImageResponse>>($"/api/v1/patients/{patient}/images?tooth=10", Json);
        Assert.DoesNotContain(forTooth10!, item => item.Id == image.Id);

        using var file = await desk.GetAsync($"/api/v1/images/{image.Id}/file");
        Assert.Equal("image/png", file.Content.Headers.ContentType?.MediaType);
        Assert.Equal(Png, await file.Content.ReadAsByteArrayAsync());

        var change = new UpdateImageRequest(ClinicalImageKind.Bitewing, [2, 3, 4, 5, 28, 29, 30, 31],
            DateTimeOffset.UtcNow.AddDays(-1).ToString("O"), "Retaken after movement", 0.04m, image.Version);
        using (var updated = await PmsTestHost.SendVerifiedAsync(desk, HttpMethod.Put, $"/api/v1/images/{image.Id}", change))
            Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        using (var stale = await PmsTestHost.SendVerifiedAsync(desk, HttpMethod.Put, $"/api/v1/images/{image.Id}", change))
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
    }

    [Fact]
    public async Task Marks_AreClinical_OnlyTheirAuthorRemovesThem_AndFindingsCanCiteTheImage()
    {
        using var desk = await host.SignInAsAsync("frontdesk");
        using var hygienist = await host.SignInAsAsync("hygienist");
        using var assistant = await host.SignInAsAsync("assistant");
        using var provider = await host.SignInAsAsync("provider");
        var patient = Id(7, 5);
        using var uploaded = await UploadAsync(desk, patient, "pa-19.png", Png, "kind=periapical&teeth=18,19,20");
        var image = (await uploaded.Content.ReadFromJsonAsync<ClinicalImageResponse>(Json))!;

        var measure = new AnnotationRequest("measure", 0.2, 0.3, 0.2, 0.6, "Bone level");
        using (var notClinical = await PmsTestHost.SendVerifiedAsync(desk, HttpMethod.Post, $"/api/v1/images/{image.Id}/annotations", measure))
            Assert.Equal(HttpStatusCode.Forbidden, notClinical.StatusCode);
        using (var outside = await PmsTestHost.SendVerifiedAsync(hygienist, HttpMethod.Post, $"/api/v1/images/{image.Id}/annotations",
                   measure with { X2 = 1.4 }))
            Assert.Equal(HttpStatusCode.BadRequest, outside.StatusCode);
        using var added = await PmsTestHost.SendVerifiedAsync(hygienist, HttpMethod.Post, $"/api/v1/images/{image.Id}/annotations", measure);
        var mark = (await added.Content.ReadFromJsonAsync<AnnotationResponse>(Json))!;
        using (var other = await PmsTestHost.SendVerifiedAsync(assistant, HttpMethod.Delete, $"/api/v1/image-annotations/{mark.Id}", new { }))
            Assert.Equal(HttpStatusCode.Forbidden, other.StatusCode);
        using (var own = await PmsTestHost.SendVerifiedAsync(hygienist, HttpMethod.Delete, $"/api/v1/image-annotations/{mark.Id}", new { }))
            Assert.Equal(HttpStatusCode.NoContent, own.StatusCode);

        using var otherPatient = await UploadAsync(desk, Id(7, 6), "pa.png", Png, "kind=periapical&teeth=19");
        var foreign = (await otherPatient.Content.ReadFromJsonAsync<ClinicalImageResponse>(Json))!;
        using (var wrong = await PmsTestHost.SendVerifiedAsync(provider, HttpMethod.Post, $"/api/v1/patients/{patient}/findings",
                   new { toothNumber = 19, note = "Radiolucency distal", imageId = foreign.Id }))
            Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        using var cited = await PmsTestHost.SendVerifiedAsync(provider, HttpMethod.Post, $"/api/v1/patients/{patient}/findings",
            new { toothNumber = 19, note = "Radiolucency distal", imageId = image.Id });
        Assert.True(cited.IsSuccessStatusCode, await cited.Content.ReadAsStringAsync());
        Assert.Equal(image.Id, (await cited.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("imageId").GetGuid());

        // A tooth note can be pinned to a spot on the X-ray; the spot needs the image, both coordinates, and stays inside it.
        using (var noImage = await PmsTestHost.SendVerifiedAsync(provider, HttpMethod.Post, $"/api/v1/patients/{patient}/findings",
                   new { toothNumber = 19, note = "Spot", imageX = 0.4, imageY = 0.5 }))
            Assert.Equal(HttpStatusCode.BadRequest, noImage.StatusCode);
        using (var half = await PmsTestHost.SendVerifiedAsync(provider, HttpMethod.Post, $"/api/v1/patients/{patient}/findings",
                   new { toothNumber = 19, note = "Spot", imageId = image.Id, imageX = 0.4 }))
            Assert.Equal(HttpStatusCode.BadRequest, half.StatusCode);
        using (var outsideImage = await PmsTestHost.SendVerifiedAsync(provider, HttpMethod.Post, $"/api/v1/patients/{patient}/findings",
                   new { toothNumber = 19, note = "Spot", imageId = image.Id, imageX = 1.2, imageY = 0.5 }))
            Assert.Equal(HttpStatusCode.BadRequest, outsideImage.StatusCode);
        using var pinned = await PmsTestHost.SendVerifiedAsync(provider, HttpMethod.Post, $"/api/v1/patients/{patient}/findings",
            new { toothNumber = 18, condition = "Decay", surfaces = new[] { "Distal" }, note = "Distal shadow", imageId = image.Id, imageX = 0.42, imageY = 0.55 });
        var note = await pinned.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0.42, note.GetProperty("imageX").GetDouble());

        // Amending the note's text keeps it on the same image and spot.
        using var amended = await PmsTestHost.SendVerifiedAsync(provider, HttpMethod.Post, $"/api/v1/findings/{note.GetProperty("id").GetGuid()}/amend",
            new { toothNumber = 18, condition = "Decay", surfaces = new[] { "Distal" }, note = "Distal shadow, watch" });
        var revision = await amended.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(amended.IsSuccessStatusCode, revision.ToString());
        Assert.Equal(image.Id, revision.GetProperty("imageId").GetGuid());
        Assert.Equal(0.55, revision.GetProperty("imageY").GetDouble());
    }

    [Fact]
    public void Denpar_ConvertsFdiNumbers_AndPicksOneRadiographPerRegion()
    {
        Assert.Equal([1, 2, 3, 8, 9], DenparLibrary.ToUniversal("18,17,16,11,21")!);
        Assert.Equal([17, 24, 25, 32], DenparLibrary.ToUniversal("38, 31, 41, 48")!);
        Assert.Null(DenparLibrary.ToUniversal("43,42,81,71"));
        Assert.Equal([32], DenparLibrary.ToUniversal("48.0")!);

        var library = new[]
        {
            new DenparLibrary.Radiograph(1, "a.jpg", [1, 2, 3], true),
            new DenparLibrary.Radiograph(2, "b.jpg", [2, 3, 4], true),
            new DenparLibrary.Radiograph(3, "c.jpg", [19, 20, 21], false),
            new DenparLibrary.Radiograph(4, "d.jpg", [18, 19], false)
        };
        var used = new HashSet<int>();
        var series = DenparLibrary.PickSeries(library, missing: [1], used);
        // Upper right molars: both 1 and 2 cover teeth 2 and 3; the one without the missing tooth wins.
        Assert.Equal([2, 4, 3], series.Select(item => item.Image.Id));
        Assert.Equal([18, 19], series[1].Teeth);
        // A second patient gets what's left, and the missing tooth is never tagged.
        var second = Assert.Single(DenparLibrary.PickSeries(library, [1], used));
        Assert.Equal(1, second.Image.Id);
        Assert.Equal([2, 3], second.Teeth);
    }

    private static async Task<HttpResponseMessage> UploadAsync(HttpClient client, Guid patient, string name, byte[] content, string query)
    {
        using var csrf = JsonDocument.Parse(await client.GetStringAsync("/api/v1/auth/csrf"));
        using var request = new HttpRequestMessage(HttpMethod.Post,
            $"/api/v1/patients/{patient}/images?fileName={Uri.EscapeDataString(name)}&{query}");
        request.Headers.Add("X-CSRF-TOKEN", csrf.RootElement.GetProperty("token").GetString());
        request.Content = new ByteArrayContent(content);
        request.Content.Headers.ContentType = new("application/octet-stream");
        return await client.SendAsync(request);
    }

    private static Guid Id(int group, int number) => Guid.Parse($"da100000-0000-4000-8{group:x3}-{number:D12}");
}
