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
