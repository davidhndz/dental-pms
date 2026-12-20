using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using DentalPMS.Api.Features.Patients;
using DentalPMS.Api.Features.ScanInbox;
using Xunit;

namespace DentalPMS.Tests;

public sealed class ScanInboxTests(PmsTestHost host) : IClassFixture<PmsTestHost>
{
    [Fact]
    public void Matcher_RanksExactNamesFirst_ToleratesTypos_AndDistrustsAWrongBirthDate()
    {
        var owen = new MatchCandidate(Guid.NewGuid(), "Owen", "Takahashi", new DateOnly(1972, 3, 9));
        var olivia = new MatchCandidate(Guid.NewGuid(), "Olivia", "Takahara", new DateOnly(1990, 1, 1));
        var patients = new[] { owen, olivia };

        Assert.Equal(("owen", "takahashi"), ScanMatcher.Split("Takahashi, Owen"));
        Assert.Equal(100, ScanMatcher.Rank("Owen Takahashi", owen.BirthDate, patients)[0].Score);
        Assert.Equal(95, ScanMatcher.Rank("Owen Takahashi", null, patients)[0].Score);
        var typo = ScanMatcher.Rank("Owen Takahasi", owen.BirthDate, patients);
        Assert.Equal(owen.PatientId, typo[0].PatientId);
        Assert.Equal(90, typo[0].Score);
        Assert.Equal(30, ScanMatcher.Rank("Owen Takahashi", new DateOnly(1972, 3, 10), patients)[0].Score);
        Assert.Empty(ScanMatcher.Rank("Nobody Here", null, patients));
    }

    [Fact]
    public async Task Inbox_FilesClearMatches_HoldsDoubtfulAndDuplicateOnes_AndIgnoresResends()
    {
        using var desk = await host.SignInAsAsync("frontdesk");
        // Letters only: the matcher ignores digits.
        var last = "Scanfile" + new string(Guid.NewGuid().ToString("N").Select(c => (char)('a' + c % 26)).Take(8).ToArray());
        var birth = new DateOnly(1981, 6, 2);
        using var created = await PmsTestHost.SendVerifiedAsync(desk, HttpMethod.Post, "/api/v1/patients",
            new PatientRequest("Mara", last, birth, null, null, null, null, null, null, null));
        var patient = (await created.Content.ReadFromJsonAsync<PatientResponse>())!.Id;

        // Exact name and birth date: filed straight to the patient, nobody needs to look.
        var exact = await PushAsync(desk, "scan-a", $"Mara {last}", birth, Stl("a"));
        Assert.True(exact.GetProperty("status").GetString() == "Filed", exact.ToString());
        Assert.True(exact.GetProperty("autoFiled").GetBoolean());
        Assert.Equal(patient, exact.GetProperty("filedPatientId").GetGuid());
        var scans = await desk.GetFromJsonAsync<JsonElement>($"/api/v1/patients/{patient}/scans");
        Assert.Equal(1, scans.GetArrayLength());

        // The scanner resends the same scan id after a dropped connection: still one scan.
        var again = await PushAsync(desk, "scan-a", $"Mara {last}", birth, Stl("a"));
        Assert.Equal(exact.GetProperty("id").GetGuid(), again.GetProperty("id").GetGuid());

        // A typo waits, with the right patient suggested first.
        var typo = await PushAsync(desk, "scan-b", $"Mara {last[..^1]}", birth, Stl("b"));
        Assert.Equal("Waiting", typo.GetProperty("status").GetString());
        Assert.Equal(patient, typo.GetProperty("suggestions")[0].GetProperty("patientId").GetGuid());

        // The same file under a new scan id waits as a duplicate.
        var duplicate = await PushAsync(desk, "scan-c", $"Mara {last}", birth, Stl("a"));
        Assert.Equal("Waiting", duplicate.GetProperty("status").GetString());
        Assert.NotEqual(JsonValueKind.Null, duplicate.GetProperty("duplicateOfScanId").ValueKind);

        // A person confirms the typo and discards the duplicate.
        using var filed = await PmsTestHost.SendVerifiedAsync(desk, HttpMethod.Post, $"/api/v1/scan-inbox/{typo.GetProperty("id").GetGuid()}/file",
            new { expectedVersion = typo.GetProperty("version").GetGuid(), patientId = patient, appointmentId = (Guid?)null });
        Assert.True(filed.IsSuccessStatusCode, await filed.Content.ReadAsStringAsync());
        var filedItem = await filed.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(filedItem.GetProperty("autoFiled").GetBoolean());
        Assert.False(string.IsNullOrEmpty(filedItem.GetProperty("filedBy").GetString()));
        using (var stale = await PmsTestHost.SendVerifiedAsync(desk, HttpMethod.Post, $"/api/v1/scan-inbox/{typo.GetProperty("id").GetGuid()}/discard",
                   new { expectedVersion = typo.GetProperty("version").GetGuid() }))
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        using var discarded = await PmsTestHost.SendVerifiedAsync(desk, HttpMethod.Post,
            $"/api/v1/scan-inbox/{duplicate.GetProperty("id").GetGuid()}/discard", new { expectedVersion = duplicate.GetProperty("version").GetGuid() });
        Assert.Equal("Discarded", (await discarded.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());

        scans = await desk.GetFromJsonAsync<JsonElement>($"/api/v1/patients/{patient}/scans");
        Assert.Equal(2, scans.GetArrayLength());
        var preview = await desk.GetByteArrayAsync($"/api/v1/scan-inbox/{typo.GetProperty("id").GetGuid()}/file");
        Assert.Equal(Stl("b"), preview);
    }

    private static byte[] Stl(string name) =>
        Encoding.ASCII.GetBytes($"solid {name}\nfacet normal 0 0 1\nouter loop\nvertex 0 0 0\nvertex 1 0 0\nvertex 0 1 0\nendloop\nendfacet\nendsolid {name}\n");

    private static async Task<JsonElement> PushAsync(HttpClient client, string externalId, string name, DateOnly birth, byte[] content)
    {
        using var csrf = JsonDocument.Parse(await client.GetStringAsync("/api/v1/auth/csrf"));
        using var request = new HttpRequestMessage(HttpMethod.Post,
            $"/api/v1/scan-inbox/scanos?externalId={externalId}{Guid.Empty:N}&fileName=scan.stl&patientName={Uri.EscapeDataString(name)}" +
            $"&birthDate={birth:yyyy-MM-dd}&arch=lower&scanner=Chair%202");
        request.Headers.Add("X-CSRF-TOKEN", csrf.RootElement.GetProperty("token").GetString());
        request.Content = new ByteArrayContent(content);
        using var response = await client.SendAsync(request);
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, body);
        return JsonDocument.Parse(body).RootElement.Clone();
    }
}
