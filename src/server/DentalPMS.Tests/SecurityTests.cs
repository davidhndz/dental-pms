using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using DentalPMS.Api.Features.Audit;
using Xunit;

namespace DentalPMS.Tests;

public sealed class SecurityTests(PmsTestHost host) : IClassFixture<PmsTestHost>
{
    [Fact]
    public async Task EachRole_GetsOnlyItsPermissions()
    {
        var patient = Id(7, 3);
        using var hygienist = await host.SignInAsAsync("hygienist");
        var session = await hygienist.GetFromJsonAsync<JsonElement>("/api/v1/auth/me");
        var permissions = session.GetProperty("permissions").EnumerateArray().Select(item => item.GetString()).ToList();
        Assert.Contains("ClinicalRecords", permissions);
        Assert.DoesNotContain("RecordPayments", permissions);
        Assert.Equal(HttpStatusCode.OK, (await hygienist.GetAsync($"/api/v1/patients/{patient}/chart")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await hygienist.GetAsync($"/api/v1/patients/{patient}/ledger")).StatusCode);

        using var billing = await host.SignInAsAsync("billing");
        Assert.Equal(HttpStatusCode.OK, (await billing.GetAsync($"/api/v1/patients/{patient}/ledger")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await billing.GetAsync("/api/v1/scheduling/options")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await billing.GetAsync($"/api/v1/patients/{patient}/chart")).StatusCode);

        using var assistant = await host.SignInAsAsync("assistant");
        Assert.Equal(HttpStatusCode.OK, (await assistant.GetAsync($"/api/v1/patients/{patient}/chart")).StatusCode);
        // An assistant reads the chart but is not a provider, so cannot write findings.
        using var finding = await PmsTestHost.SendVerifiedAsync(assistant, HttpMethod.Post, $"/api/v1/patients/{patient}/findings",
            new { toothNumber = 3, condition = "Decay", surfaces = new[] { "Occlusal" } });
        Assert.Equal(HttpStatusCode.Forbidden, finding.StatusCode);

        using var manager = await host.SignInAsAsync("manager");
        Assert.Equal(HttpStatusCode.OK, (await manager.GetAsync("/api/v1/audit")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.GetAsync("/api/v1/practice")).StatusCode);
        using var desk = await host.SignInAsAsync("frontdesk");
        Assert.Equal(HttpStatusCode.Forbidden, (await desk.GetAsync("/api/v1/audit")).StatusCode);
    }

    [Fact]
    public async Task PatientReadsAndChanges_AreAudited()
    {
        var patient = Id(7, 4);
        using var desk = await host.SignInAsAsync("frontdesk");
        Assert.Equal(HttpStatusCode.OK, (await desk.GetAsync($"/api/v1/patients/{patient}")).StatusCode);
        using var change = await PmsTestHost.SendVerifiedAsync(desk, HttpMethod.Post, $"/api/v1/patients/{patient}/adjustments",
            new { requestId = Guid.NewGuid(), amount = "10.00", type = "DebitAdjustment", reason = "Synthetic audit check" });
        change.EnsureSuccessStatusCode();
        // A list that names no patient is not a record read, so it is not logged.
        await desk.GetAsync("/api/v1/recall-types");

        using var admin = await host.SignInAsAsync("admin");
        var page = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/audit?patientId={patient}");
        var rows = page.GetProperty("items").EnumerateArray().ToList();
        Assert.Contains(rows, row => row.GetProperty("action").GetString() == "Read" &&
            row.GetProperty("description").GetString() == "Opened the patient record" &&
            row.GetProperty("staffName").GetString() == "Jamie Ortiz");
        Assert.Contains(rows, row => row.GetProperty("action").GetString() == "Change" &&
            row.GetProperty("route").GetString()!.EndsWith("/adjustments"));
        var everything = await admin.GetFromJsonAsync<JsonElement>("/api/v1/audit?action=Read");
        Assert.DoesNotContain(everything.GetProperty("items").EnumerateArray(),
            row => row.GetProperty("route").GetString() == "/api/v1/recall-types");
    }

    [Fact]
    public void AuditDescriptions_ArePlain()
    {
        Assert.Equal("Viewed ledger", AuditEndpoints.Describe("GET", "/api/v1/patients/{id:guid}/ledger"));
        Assert.Equal("Changed recalls", AuditEndpoints.Describe("PUT", "/api/v1/patients/{id:guid}/recalls/{typeId:guid}"));
    }

    [Fact]
    public async Task AuthenticatorApp_IsNeededAtSignIn_OnceTurnedOn()
    {
        using var assistant = await host.SignInAsAsync("assistant");
        using var setup = await PmsTestHost.SendVerifiedAsync(assistant, HttpMethod.Post, "/api/v1/auth/mfa/setup", new { });
        var key = (await setup.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("key").GetString()!;
        using var wrong = await PmsTestHost.SendVerifiedAsync(assistant, HttpMethod.Post, "/api/v1/auth/mfa/enable", new { code = "000000" });
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        using var enable = await PmsTestHost.SendVerifiedAsync(assistant, HttpMethod.Post, "/api/v1/auth/mfa/enable", new { code = Totp(key) });
        Assert.Equal(HttpStatusCode.OK, enable.StatusCode);
        var recovery = (await enable.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("recoveryCodes")[0].GetString()!;

        using var fresh = host.CreateClient();
        using var passwordOnly = await PmsTestHost.SignInAsync(fresh, "assistant");
        Assert.Equal(HttpStatusCode.Unauthorized, passwordOnly.StatusCode);
        Assert.Equal("MFA_REQUIRED", (await passwordOnly.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());

        using var withCode = await Login(fresh, Totp(key));
        Assert.Equal(HttpStatusCode.OK, withCode.StatusCode);
        Assert.True((await withCode.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("mfaEnabled").GetBoolean());

        // A recovery code works once.
        using var second = host.CreateClient();
        using var recovered = await Login(second, recovery);
        Assert.Equal(HttpStatusCode.OK, recovered.StatusCode);
        using var third = host.CreateClient();
        using var reused = await Login(third, recovery);
        Assert.Equal(HttpStatusCode.Unauthorized, reused.StatusCode);

        using var off = await PmsTestHost.SendVerifiedAsync(fresh, HttpMethod.Post, "/api/v1/auth/mfa/disable", new { code = Totp(key) });
        Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        using var plain = host.CreateClient();
        using var back = await PmsTestHost.SignInAsync(plain, "assistant");
        Assert.Equal(HttpStatusCode.OK, back.StatusCode);
    }

    [Fact]
    public async Task RefusedRequests_AndRecordsOpenedByTheirOwnId_AreAudited()
    {
        var patient = Id(7, 5);
        using var desk = await host.SignInAsAsync("frontdesk");
        using var billing = await host.SignInAsAsync("billing");
        Assert.Equal(HttpStatusCode.Forbidden, (await desk.GetAsync($"/api/v1/patients/{patient}/chart")).StatusCode);
        // Refused even though the list names no patient.
        Assert.Equal(HttpStatusCode.Forbidden, (await billing.GetAsync("/api/v1/messages/inbox")).StatusCode);

        using var csrf = JsonDocument.Parse(await desk.GetStringAsync("/api/v1/auth/csrf"));
        using var upload = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/patients/{patient}/scans?fileName=audit.stl");
        upload.Headers.Add("X-CSRF-TOKEN", csrf.RootElement.GetProperty("token").GetString());
        upload.Content = new ByteArrayContent("solid synthetic\nendsolid synthetic\n"u8.ToArray());
        upload.Content.Headers.ContentType = new("application/octet-stream");
        using var uploaded = await desk.SendAsync(upload);
        uploaded.EnsureSuccessStatusCode();
        var scan = (await uploaded.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await desk.GetAsync($"/api/v1/scans/{scan}")).StatusCode);

        using var admin = await host.SignInAsAsync("admin");
        var rows = (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/audit?patientId={patient}")).GetProperty("items").EnumerateArray().ToList();
        Assert.Contains(rows, row => row.GetProperty("route").GetString()!.EndsWith("/chart") && row.GetProperty("status").GetInt32() == 403 &&
            row.GetProperty("staffName").GetString() == "Jamie Ortiz");
        // The scan's address has no patient in it, but the entry still says whose scan it was.
        Assert.Contains(rows, row => row.GetProperty("route").GetString() == "/api/v1/scans/{id:guid}" &&
            row.GetProperty("recordId").GetGuid() == scan && row.GetProperty("status").GetInt32() == 200);
        var everyone = await admin.GetFromJsonAsync<JsonElement>("/api/v1/audit?action=Read");
        Assert.Contains(everyone.GetProperty("items").EnumerateArray(), row =>
            row.GetProperty("route").GetString() == "/api/v1/messages/inbox" && row.GetProperty("status").GetInt32() == 403);
    }

    private static Task<HttpResponseMessage> Login(HttpClient client, string code) =>
        PmsTestHost.SendVerifiedAsync(client, HttpMethod.Post, "/api/v1/auth/login",
            new { username = "assistant", password = PmsTestHost.Password, code });

    /// <summary>The current RFC 6238 code (SHA-1, 30 seconds, 6 digits) for a base32 key, as an authenticator app shows it.</summary>
    private static string Totp(string base32)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var bits = string.Concat(base32.TrimEnd('=').ToUpperInvariant().Select(c => Convert.ToString(alphabet.IndexOf(c), 2).PadLeft(5, '0')));
        var key = Enumerable.Range(0, bits.Length / 8).Select(i => Convert.ToByte(bits.Substring(i * 8, 8), 2)).ToArray();
        var counter = BitConverter.GetBytes(DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30);
        if (BitConverter.IsLittleEndian) Array.Reverse(counter);
        var hash = HMACSHA1.HashData(key, counter);
        var offset = hash[^1] & 0x0F;
        var value = ((hash[offset] & 0x7F) << 24) | (hash[offset + 1] << 16) | (hash[offset + 2] << 8) | hash[offset + 3];
        return (value % 1_000_000).ToString("D6");
    }

    private static Guid Id(int group, int number) => Guid.Parse($"da100000-0000-4000-8{group:x3}-{number:D12}");
}
