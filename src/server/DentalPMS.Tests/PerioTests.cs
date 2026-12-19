using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DentalPMS.Api.Features.Clinical;
using Xunit;

namespace DentalPMS.Tests;

public sealed class PerioTests(PmsTestHost host) : IClassFixture<PmsTestHost>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task Charting_SavesDrafts_FinalizesOnce_AndTheNextExamComparesAgainstIt()
    {
        var patient = Id(7, 3);
        using var hygienist = await host.SignInAsAsync("hygienist");
        using var assistant = await host.SignInAsAsync("assistant");
        using var desk = await host.SignInAsAsync("frontdesk");

        var exam = await StartAsync(hygienist, patient);
        Assert.Equal(32, exam.Teeth.Count);
        Assert.Null(exam.Previous);
        Assert.Equal(exam.Id, (await StartAsync(assistant, patient)).Id);

        // The assistant records what the hygienist calls out.
        var teeth = exam.Teeth.ToArray();
        teeth[2] = teeth[2] with { Depths = [5, 4, 3, 3, 4, 6], Bleeding = [true, false, false, false, false, true], Mobility = 1 };
        teeth[7] = teeth[7] with { Depths = [2, 2, 2, 3, 2, 2] };
        using (var saved = await PmsTestHost.SendVerifiedAsync(assistant, HttpMethod.Put, $"/api/v1/perio-exams/{exam.Id}",
                   new SavePerioRequest(exam.Version, teeth, "Generalized mild inflammation")))
        {
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
            var body = await saved.Content.ReadFromJsonAsync<JsonElement>(Json);
            var summary = body.GetProperty("summary");
            Assert.Equal(12, summary.GetProperty("sitesMeasured").GetInt32());
            Assert.Equal(4, summary.GetProperty("sites4Plus").GetInt32());
            Assert.Equal(2, summary.GetProperty("sites5Plus").GetInt32());
            Assert.Equal(6, summary.GetProperty("deepestPocket").GetInt32());
        }

        using (var stale = await PmsTestHost.SendVerifiedAsync(assistant, HttpMethod.Put, $"/api/v1/perio-exams/{exam.Id}",
                   new SavePerioRequest(exam.Version, teeth, null)))
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);

        var current = (await hygienist.GetFromJsonAsync<PerioExamResponse>($"/api/v1/perio-exams/{exam.Id}", Json))!;
        var bad = current.Teeth.ToArray();
        bad[0] = bad[0] with { Depths = [20, null, null, null, null, null] };
        using (var invalid = await PmsTestHost.SendVerifiedAsync(hygienist, HttpMethod.Put, $"/api/v1/perio-exams/{exam.Id}",
                   new SavePerioRequest(current.Version, bad, null)))
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        using (var denied = await desk.GetAsync($"/api/v1/patients/{patient}/perio-exams"))
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using (var notTreating = await PmsTestHost.SendVerifiedAsync(assistant, HttpMethod.Post,
                   $"/api/v1/perio-exams/{exam.Id}/finalize", new FinalizePerioRequest(current.Version)))
            Assert.Equal(HttpStatusCode.Forbidden, notTreating.StatusCode);

        using (var finalized = await PmsTestHost.SendVerifiedAsync(hygienist, HttpMethod.Post,
                   $"/api/v1/perio-exams/{exam.Id}/finalize", new FinalizePerioRequest(current.Version)))
        {
            Assert.Equal(HttpStatusCode.OK, finalized.StatusCode);
            var done = (await finalized.Content.ReadFromJsonAsync<PerioExamResponse>(Json))!;
            Assert.NotNull(done.FinalizedAt);
            using var locked = await PmsTestHost.SendVerifiedAsync(hygienist, HttpMethod.Put, $"/api/v1/perio-exams/{exam.Id}",
                new SavePerioRequest(done.Version, teeth, null));
            Assert.Equal(HttpStatusCode.Conflict, locked.StatusCode);
        }

        var next = await StartAsync(hygienist, patient);
        Assert.NotEqual(exam.Id, next.Id);
        Assert.Equal(exam.Id, next.Previous?.Id);
        Assert.Equal([5, 4, 3, 3, 4, 6], next.PreviousTeeth.Single(tooth => tooth.Tooth == 3).Depths);
        var list = await hygienist.GetFromJsonAsync<List<PerioExamItem>>($"/api/v1/patients/{patient}/perio-exams", Json);
        Assert.Equal(2, list!.Count);
    }

    private static async Task<PerioExamResponse> StartAsync(HttpClient client, Guid patient)
    {
        using var response = await PmsTestHost.SendVerifiedAsync(client, HttpMethod.Post, $"/api/v1/patients/{patient}/perio-exams", new { });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<PerioExamResponse>(Json))!;
    }

    private static Guid Id(int group, int number) => Guid.Parse($"da100000-0000-4000-8{group:x3}-{number:D12}");
}
