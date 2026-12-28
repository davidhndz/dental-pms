using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using DentalPMS.Api.Features.Billing;
using DentalPMS.Api.Features.Presentation.Agent;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DentalPMS.Tests;

public sealed class ChairsidePresentationTests(PmsTestHost host) : IClassFixture<PmsTestHost>
{
    private static readonly byte[] Stl = Encoding.ASCII.GetBytes("solid synthetic\nendsolid synthetic\n");
    private static readonly string Signature = "data:image/png;base64," + Convert.ToBase64String(
        [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, .. Enumerable.Repeat((byte)7, 120)]);
    private static readonly Guid ChairsideCrown = Id(10, 15);
    private static readonly Guid Filling = Id(10, 4);

    // ---- Estimates and payment plans: plain arithmetic -------------------------------------------------------------

    [Fact]
    public void Estimate_AppliesDeductibleThenCoverage()
    {
        var plan = Plan(maximum: 1500, used: 0, deductible: 50, met: 0);
        var estimate = BenefitEstimator.Estimate(1200m, BenefitCategory.Major, plan);

        Assert.Equal(50m, estimate.DeductibleApplied);
        Assert.Equal(575m, estimate.InsurancePays);
        Assert.Equal(625m, estimate.PatientPays);
        Assert.False(estimate.CappedByMaximum);
        Assert.Equal(estimate.Fee, estimate.InsurancePays + estimate.PatientPays);
    }

    [Fact]
    public void Estimate_CapsAtTheAnnualMaximumLeft_AndSkipsTheDeductibleForPreventiveCare()
    {
        var capped = BenefitEstimator.Estimate(1100m, BenefitCategory.Major, Plan(maximum: 1000, used: 800, deductible: 50, met: 50));
        Assert.True(capped.CappedByMaximum);
        Assert.Equal(200m, capped.InsurancePays);
        Assert.Equal(900m, capped.PatientPays);

        var preventive = BenefitEstimator.Estimate(110m, BenefitCategory.Preventive, Plan(maximum: 1500, used: 0, deductible: 50, met: 0));
        Assert.Equal(0m, preventive.DeductibleApplied);
        Assert.Equal(110m, preventive.InsurancePays);
        Assert.Equal(0m, preventive.PatientPays);
    }

    [Fact]
    public void Estimate_NotCoveredOrNoPlan_PatientPaysTheFee()
    {
        Assert.Equal(300m, BenefitEstimator.Estimate(300m, BenefitCategory.NotCovered, Plan(1500, 0, 50, 0)).PatientPays);
        var none = BenefitEstimator.Estimate(300m, BenefitCategory.Major, null);
        Assert.False(none.HasPlan);
        Assert.Equal(300m, none.PatientPays);
    }

    [Theory]
    [InlineData("D2391", BenefitCategory.Basic)]
    [InlineData("D2740", BenefitCategory.Major)]
    [InlineData("D1110", BenefitCategory.Preventive)]
    [InlineData("D8080", BenefitCategory.NotCovered)]
    [InlineData("D9944", BenefitCategory.Major)]
    [InlineData("D9941", BenefitCategory.NotCovered)]
    [InlineData("FIT", BenefitCategory.NotCovered)]
    [InlineData("unknown", BenefitCategory.NotCovered)]
    public void Categories_FollowCdtRangesAndDemoCodes(string code, BenefitCategory expected) =>
        Assert.Equal(expected, BenefitCategories.For(code));

    [Fact]
    public void PaymentPlans_SplitEvenly_AndTheLastPaymentAbsorbsRounding()
    {
        var options = PaymentPlans.For(1000m);
        Assert.Equal([0, 3, 6, 12], options.Select(option => option.Months));
        foreach (var option in options.Where(option => option.Months > 0))
            Assert.Equal(1000m, option.Monthly * (option.Months - 1) + option.Last);

        var three = options.Single(option => option.Months == 3);
        Assert.Equal(333.33m, three.Monthly);
        Assert.Equal(333.34m, three.Last);
        Assert.Single(PaymentPlans.For(60m));
    }

    // ---- Guard on model drafts ----------------------------------------------------------------------------------------

    [Fact]
    public void Guard_AcceptsCopiedFigures_AndRejectsInventedOnesOrPressure()
    {
        var facts = new WriterFacts("adult", [new WriterItem("item-1", 19, "Decay", ["Occlusal"], null, "Chairside crown",
            "D2740", "Major", [new WriterOption("SameDay", "Printed here", true, "today at 2:40 PM", "Fitting today at 3:40 PM",
                "$1,100.00", "$525.00", "$575.00", 50, ["3 payments of $191.66 (last $191.68)"], null)])]);
        PresentationDraft Draft(string text) => new([new DraftItem("item-1", "Tooth 19: a cavity", text, "")], "Summary.", [], "x", null, null);

        Assert.Null(DraftGuard.Problem(Draft("Ready today at 2:40 PM. You pay $575.00, the plan covers 50%."), facts));
        Assert.NotNull(DraftGuard.Problem(Draft("You pay $500."), facts));
        Assert.NotNull(DraftGuard.Problem(Draft("Ready at 1:15 PM."), facts));
        Assert.NotNull(DraftGuard.Problem(Draft("Covered at 80%."), facts));
        Assert.NotNull(DraftGuard.Problem(Draft("We guarantee it will be covered."), facts));
        Assert.NotNull(DraftGuard.Problem(new PresentationDraft([], "Summary.", [], "x", null, null), facts));

        // Caveats are for the patient: a note to the dentist falls back to the template.
        PresentationDraft WithCaveat(string caveat) =>
            new([new DraftItem("item-1", "Tooth 19: a cavity", "Ready today at 2:40 PM.", "")], "Summary.", [caveat], "x", null, null);
        Assert.Null(DraftGuard.Problem(WithCaveat("Insurance amounts are estimates, not a promise of payment."), facts));
        Assert.NotNull(DraftGuard.Problem(WithCaveat("The procedure is listed as a crown. Please confirm with the dentist."), facts));
        Assert.NotNull(DraftGuard.Problem(WithCaveat("No timing is stated in the text. Please check the screen times."), facts));
    }

    // ---- Scan markers -----------------------------------------------------------------------------------------------

    [Fact]
    public async Task Markers_PinAFindingToTheScan_AndFollowAmendments()
    {
        await SeedAsync();
        using var provider = await host.SignInAsAsync("provider");
        using var desk = await host.SignInAsAsync("frontdesk");
        var patient = Id(7, 1);
        var scan = await UploadAsync(desk, patient, "upper.stl", Stl);
        var finding = await FindingAsync(provider, patient, 3, "Decay", ["Occlusal"]);

        using var denied = await PostAsync(desk, $"/api/v1/scans/{scan}/markers", Marker(finding));
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using var created = await PostAsync(provider, $"/api/v1/scans/{scan}/markers", Marker(finding));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var bad = await PostAsync(provider, $"/api/v1/scans/{scan}/markers", new { findingId = finding, point = new[] { 1.0 }, normal = new[] { 0.0, 0, 1 } });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);

        using var amended = await PostAsync(provider, $"/api/v1/findings/{finding}/amend",
            new { toothNumber = 3, condition = "Decay", surfaces = new[] { "Occlusal", "Mesial" }, note = "Wider than it looked", resolved = false });
        amended.EnsureSuccessStatusCode();

        var markers = await desk.GetFromJsonAsync<JsonElement>($"/api/v1/scans/{scan}/markers");
        var marker = Assert.Single(markers.EnumerateArray());
        Assert.Equal(3, marker.GetProperty("toothNumber").GetInt32());
        Assert.Equal("Wider than it looked", marker.GetProperty("note").GetString());
        Assert.Equal(2, marker.GetProperty("surfaces").GetArrayLength());
        Assert.Equal(3, marker.GetProperty("point").GetArrayLength());
    }

    // ---- Presentation, end to end ---------------------------------------------------------------------------------

    [Fact]
    public async Task Presentation_ShowsTheLiveReadyTime_AndOneAcceptOrdersPrintsAndBooksTheFitting()
    {
        await SeedAsync();
        using var provider = await host.SignInAsAsync("provider");
        using var desk = await host.SignInAsAsync("frontdesk");
        var patient = Id(7, 2);
        var scan = await UploadAsync(desk, patient, "lower.stl", Stl);
        var finding = await FindingAsync(provider, patient, 19, "Decay", ["Occlusal", "Distal"]);
        var crown = await ProposeAsync(provider, patient, ChairsideCrown, 19, finding);
        var filling = await ProposeAsync(provider, patient, Filling, 3, null, ["Occlusal"]);

        var presentation = await PrepareAsync(provider, patient, scan, crown, filling);
        Assert.Equal("Draft", presentation.GetProperty("status").GetString());
        Assert.Equal("template", presentation.GetProperty("content").GetProperty("writtenBy").GetString());
        var items = presentation.GetProperty("content").GetProperty("items");
        Assert.Equal(2, items.GetArrayLength());
        var crownItem = items[0];
        Assert.Contains("Tooth 19", crownItem.GetProperty("headline").GetString());
        var options = crownItem.GetProperty("options").EnumerateArray().ToDictionary(option => option.GetProperty("kind").GetString()!);
        Assert.Equal(["SameDay", "Lab", "Defer"], options.Keys);
        var sameDay = options["SameDay"];
        Assert.True(sameDay.GetProperty("available").GetBoolean(), sameDay.GetProperty("note").ToString());
        Assert.Equal(1100m, sameDay.GetProperty("estimate").GetProperty("fee").GetDecimal());
        Assert.True(sameDay.GetProperty("payments").GetArrayLength() == 4);

        // The ready time is the production planner's own answer, not an estimate of it.
        var preview = await PlanAsync(desk, crown, scan);
        Assert.Equal(preview.GetProperty("production").GetProperty("ready").GetDateTimeOffset(),
            sameDay.GetProperty("readyAt").GetDateTimeOffset());
        var fillingOptions = items[1].GetProperty("options").EnumerateArray().Select(option => option.GetProperty("kind").GetString());
        Assert.Equal(["InOffice", "Defer"], fillingOptions);

        // A visit booked later shows the soonest open times: in the future, soonest first, one per day, with a provider.
        var inOffice = items[1].GetProperty("options")[0].GetProperty("times").EnumerateArray().ToList();
        Assert.InRange(inOffice.Count, 1, 3);
        var starts = inOffice.Select(time => time.GetProperty("start").GetDateTimeOffset()).ToList();
        Assert.All(starts, start => Assert.True(start > DateTimeOffset.UtcNow.AddMinutes(-1)));
        Assert.Equal(starts.Order(), starts);
        Assert.Equal(starts.Count, starts.Select(start => start.UtcDateTime.Date).Distinct().Count());
        Assert.All(inOffice, time => Assert.False(string.IsNullOrWhiteSpace(time.GetProperty("providerName").GetString())));
        // A lab-made crown is fitted only after the lab sends it back.
        var lab = options["Lab"];
        var labReady = lab.GetProperty("readyAt").GetDateTimeOffset();
        Assert.All(lab.GetProperty("times").EnumerateArray(),
            time => Assert.True(time.GetProperty("start").GetDateTimeOffset() >= labReady));
        Assert.Equal(0, sameDay.GetProperty("times").ValueKind == JsonValueKind.Array ? sameDay.GetProperty("times").GetArrayLength() : 0);

        var id = presentation.GetProperty("id").GetGuid();
        using var early = await AcceptAsync(desk, presentation, crown, filling);
        Assert.Equal(HttpStatusCode.Conflict, early.StatusCode);
        Assert.Contains("PRESENTATION_NOT_PRESENTED", await early.Content.ReadAsStringAsync());

        presentation = await SendAsync(provider, $"/api/v1/presentations/{id}/present", new { version = Version(presentation) });
        Assert.Equal("Presented", presentation.GetProperty("status").GetString());

        using var unsigned = await PostAsync(desk, $"/api/v1/presentations/{id}/accept", new
        {
            version = Version(presentation),
            choices = new[] { new { treatmentItemId = crown, kind = "SameDay", months = 6 }, new { treatmentItemId = filling, kind = "Defer", months = 0 } },
            signatureName = "",
            signature = ""
        });
        Assert.Equal(HttpStatusCode.BadRequest, unsigned.StatusCode);

        using var accepted = await AcceptAsync(desk, presentation, crown, filling);
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        var result = await accepted.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Accepted", result.GetProperty("status").GetString());
        Assert.True(result.GetProperty("signed").GetBoolean());
        var choices = result.GetProperty("choices");
        Assert.Equal("Printing booked", choices[0].GetProperty("outcome").GetString());
        Assert.Contains("6 payments", choices[0].GetProperty("paymentLabel").GetString());
        Assert.Equal("Waiting for now", choices[1].GetProperty("outcome").GetString());

        await using var scope = host.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
        var requirement = await database.FabricationRequirements.SingleAsync(row => row.TreatmentItemId == crown);
        var job = await database.PrintJobs.SingleAsync(row => row.FabricationRequirementId == requirement.Id);
        Assert.Equal("Scheduled", job.Status.ToString());
        // Booking the fitting links the treatment to that visit.
        Assert.Equal("Scheduled", (await database.TreatmentItems.SingleAsync(row => row.Id == crown)).Status.ToString());
        Assert.Equal("Proposed", (await database.TreatmentItems.SingleAsync(row => row.Id == filling)).Status.ToString());
        Assert.True(await database.Appointments.AnyAsync(row => row.Id == requirement.DeliveryAppointmentId));
        // The monthly plan the patient chose is now a payment plan on their account; the deferred item made none.
        var paymentPlan = await database.PaymentPlans.SingleAsync(row => row.PresentationId == result.GetProperty("id").GetGuid());
        Assert.Equal(6, paymentPlan.Months);
        Assert.True(paymentPlan.Total > 0);

        using var again = await AcceptAsync(desk, result, crown, filling);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
    }

    // ---- Agent: the real SDK loop against a local fake of the Messages API ------------------------------------------

    [Fact]
    public async Task Agent_UsesTheModelDraft_WhenItPassesTheGuard_AndRecordsItsWork()
    {
        await SeedAsync();
        var patient = Id(7, 3);
        await using var fake = FakeMessages.Start(Good);
        using var provider = await host.SignInAsAsync("provider", settings: AgentSettings(fake.Url));
        using var desk = await host.SignInAsAsync("frontdesk");
        var finding = await FindingAsync(provider, patient, 14, "Decay", ["Occlusal"]);
        var filling = await ProposeAsync(provider, patient, Filling, 14, finding, ["Occlusal"]);

        var presentation = await PrepareAsync(provider, patient, null, filling);
        var content = presentation.GetProperty("content");
        Assert.StartsWith("anthropic:", content.GetProperty("writtenBy").GetString());
        Assert.Equal("Tooth 14: a small cavity", content.GetProperty("items")[0].GetProperty("headline").GetString());
        var run = presentation.GetProperty("agentRun");
        Assert.Equal("Used", run.GetProperty("outcome").GetString());
        Assert.Equal(2400, run.GetProperty("inputTokens").GetInt64());
        Assert.Contains(run.GetProperty("trace").EnumerateArray(), step => step.GetProperty("step").GetString() == "get_findings");

        // The model saw the case, never the patient: no name, number or record id went out.
        var sent = string.Join("\n", fake.Requests);
        Assert.All(fake.Keys, headers => Assert.Contains("ANTHROPIC-KEY-FOR-TESTS", headers));
        foreach (var secret in new[] { "Theo", "Mina", "Park", "PT-1003", patient.ToString(), filling.ToString(), finding.ToString() })
            Assert.DoesNotContain(secret, sent);

        var health = await desk.GetStringAsync("/health/ready");
        Assert.DoesNotContain("ANTHROPIC-KEY-FOR-TESTS", health);
    }

    [Fact]
    public async Task Agent_FallsBackToTheTemplate_WhenTheDraftInventsAPrice()
    {
        await SeedAsync();
        var patient = Id(7, 4);
        await using var fake = FakeMessages.Start(InventedPrice);
        using var provider = await host.SignInAsAsync("provider", settings: AgentSettings(fake.Url));
        var finding = await FindingAsync(provider, patient, 30, "Decay", ["Occlusal"]);
        var filling = await ProposeAsync(provider, patient, Filling, 30, finding, ["Occlusal"]);

        var presentation = await PrepareAsync(provider, patient, null, filling);
        var content = presentation.GetProperty("content");
        Assert.Equal("template", content.GetProperty("writtenBy").GetString());
        Assert.Contains("$49.00", content.GetProperty("fallbackReason").GetString());
        Assert.Equal("Rejected", presentation.GetProperty("agentRun").GetProperty("outcome").GetString());
    }

    private static Dictionary<string, string?> AgentSettings(string url) => new()
    {
        ["Agent:Provider"] = "anthropic",
        ["Agent:BaseUrl"] = url,
        ["ANTHROPIC_API_KEY"] = "ANTHROPIC-KEY-FOR-TESTS"
    };

    private static string Good(int turn) => turn switch
    {
        1 => ToolUse("toolu_1", "get_findings", new { }),
        2 => ToolUse("toolu_2", "submit_draft", new
        {
            items = new[] { new { key = "item-1", headline = "Tooth 14: a small cavity", explanation = "There is a small soft spot on the chewing side.", why_now = "Small ones are easier to fix." } },
            summary = "You can have this done here in the office or wait.",
            caveats = Array.Empty<string>()
        }),
        _ => Text("Done.")
    };

    private static string InventedPrice(int turn) => turn switch
    {
        1 => ToolUse("toolu_1", "submit_draft", new
        {
            items = new[] { new { key = "item-1", headline = "Tooth 30", explanation = "A cavity. It costs $49.00 today.", why_now = "" } },
            summary = "Short.",
            caveats = Array.Empty<string>()
        }),
        _ => Text("Done.")
    };

    private static string ToolUse(string id, string name, object input) => JsonSerializer.Serialize(new
    {
        id = $"msg_{id}",
        type = "message",
        role = "assistant",
        model = "claude-sonnet-5-5",
        content = new object[] { new { type = "tool_use", id, name, input } },
        stop_reason = "tool_use",
        stop_sequence = (string?)null,
        usage = new { input_tokens = 1200, output_tokens = 150 }
    });

    private static string Text(string text) => JsonSerializer.Serialize(new
    {
        id = "msg_end",
        type = "message",
        role = "assistant",
        model = "claude-sonnet-5-5",
        content = new object[] { new { type = "text", text } },
        stop_reason = "end_turn",
        stop_sequence = (string?)null,
        usage = new { input_tokens = 0, output_tokens = 5 }
    });

    /// <summary>A stand-in for the Messages API that replays canned turns, so the SDK's own tool loop is exercised.</summary>
    private sealed class FakeMessages : IAsyncDisposable
    {
        private readonly HttpListener _listener = new();
        private readonly Func<int, string> _turns;
        private readonly Task _loop;
        public List<string> Requests { get; } = [];
        public List<string> Keys { get; } = [];
        public string Url { get; }

        private FakeMessages(Func<int, string> turns)
        {
            _turns = turns;
            var socket = new TcpListener(IPAddress.Loopback, 0);
            socket.Start();
            var port = ((IPEndPoint)socket.LocalEndpoint).Port;
            socket.Stop();
            Url = $"http://127.0.0.1:{port}";
            _listener.Prefixes.Add(Url + "/");
            _listener.Start();
            _loop = Task.Run(LoopAsync);
        }

        public static FakeMessages Start(Func<int, string> turns) => new(turns);

        private async Task LoopAsync()
        {
            var turn = 0;
            while (_listener.IsListening)
            {
                HttpListenerContext context;
                try { context = await _listener.GetContextAsync(); }
                catch (Exception) { return; }

                using var reader = new StreamReader(context.Request.InputStream);
                var text = await reader.ReadToEndAsync();
                lock (Requests) Requests.Add(text);
                Keys.Add(string.Join(";", context.Request.Headers.AllKeys.Select(key => $"{key}={context.Request.Headers[key]}")));
                var body = Encoding.UTF8.GetBytes(_turns(++turn));
                context.Response.ContentType = "application/json";
                context.Response.StatusCode = 200;
                await context.Response.OutputStream.WriteAsync(body);
                context.Response.Close();
            }
        }

        public async ValueTask DisposeAsync()
        {
            _listener.Stop();
            _listener.Close();
            await _loop;
        }
    }

    // ---- Helpers ----------------------------------------------------------------------------------------------------

    [Fact]
    public async Task ChoosingTheOutsideLab_CreatesALabCaseWaitingToBeSent()
    {
        await SeedAsync();
        using var provider = await host.SignInAsAsync("provider");
        using var desk = await host.SignInAsAsync("frontdesk");
        var patient = Id(7, 9);
        var scan = await UploadAsync(desk, patient, "lower.stl", Stl);
        var finding = await FindingAsync(provider, patient, 19, "Decay", ["Occlusal", "Distal"]);
        var crown = await ProposeAsync(provider, patient, ChairsideCrown, 19, finding);
        var presentation = await PrepareAsync(provider, patient, scan, crown);
        presentation = await SendAsync(provider, $"/api/v1/presentations/{presentation.GetProperty("id").GetGuid()}/present",
            new { version = Version(presentation) });
        using var accepted = await PostAsync(desk, $"/api/v1/presentations/{presentation.GetProperty("id").GetGuid()}/accept", new
        {
            version = Version(presentation),
            choices = new[] { new { treatmentItemId = crown, kind = "Lab", months = 0 } },
            signatureName = "Synthetic Patient",
            signature = Signature
        });
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);

        var cases = await desk.GetFromJsonAsync<JsonElement>($"/api/v1/lab-cases?patientId={patient}");
        var labCase = Assert.Single(cases.EnumerateArray());
        Assert.Equal("ToSend", labCase.GetProperty("status").GetString());
        Assert.Equal(19, labCase.GetProperty("toothNumber").GetInt32());
        Assert.Equal(crown, labCase.GetProperty("treatmentItemId").GetGuid());
        Assert.Equal("Send to the lab", labCase.GetProperty("next").GetString());
    }

    private static CoverageTerms Plan(decimal maximum, decimal used, decimal deductible, decimal met) =>
        new("Demo plan", maximum, used, deductible, met, 100, 80, 50);

    private static object Marker(Guid finding) => new { findingId = finding, point = new[] { 1.5, -2.0, 3.25 }, normal = new[] { 0.0, 0.0, 1.0 } };

    private static Guid Version(JsonElement presentation) => presentation.GetProperty("version").GetGuid();

    private static Task<HttpResponseMessage> AcceptAsync(HttpClient client, JsonElement presentation, Guid crown, Guid filling) =>
        PostAsync(client, $"/api/v1/presentations/{presentation.GetProperty("id").GetGuid()}/accept", new
        {
            version = Version(presentation),
            choices = new[] { new { treatmentItemId = crown, kind = "SameDay", months = 6 }, new { treatmentItemId = filling, kind = "Defer", months = 0 } },
            signatureName = "Synthetic Patient",
            signature = Signature
        });

    private static async Task<JsonElement> PrepareAsync(HttpClient provider, Guid patient, Guid? scan, params Guid[] items)
    {
        using var response = await PostAsync(provider, $"/api/v1/patients/{patient}/presentations",
            new { scanId = scan, treatmentItemIds = items });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<JsonElement> SendAsync(HttpClient client, string path, object body)
    {
        using var response = await PostAsync(client, path, body);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<Guid> FindingAsync(HttpClient provider, Guid patient, int tooth, string condition, string[] surfaces)
    {
        using var response = await PostAsync(provider, $"/api/v1/patients/{patient}/findings",
            new { toothNumber = tooth, condition, surfaces, note = (string?)null, resolved = false });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private static async Task<Guid> ProposeAsync(HttpClient provider, Guid patient, Guid catalog, int? tooth, Guid? finding,
        string[]? surfaces = null)
    {
        using var plan = await PostAsync(provider, "/api/v1/treatment-plans", new { patientId = patient, name = "Chairside plan" });
        var planId = (await plan.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        using var item = await PostAsync(provider, $"/api/v1/treatment-plans/{planId}/items",
            new { catalogId = catalog, toothNumber = tooth, surfaces, findingId = finding });
        Assert.True(item.IsSuccessStatusCode, await item.Content.ReadAsStringAsync());
        return (await item.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private static async Task<Guid> UploadAsync(HttpClient client, Guid patient, string name, byte[] content)
    {
        using var csrf = JsonDocument.Parse(await client.GetStringAsync("/api/v1/auth/csrf"));
        using var request = new HttpRequestMessage(HttpMethod.Post,
            $"/api/v1/patients/{patient}/scans?fileName={Uri.EscapeDataString(name)}");
        request.Headers.Add("X-CSRF-TOKEN", csrf.RootElement.GetProperty("token").GetString());
        request.Content = new ByteArrayContent(content);
        request.Content.Headers.ContentType = new("application/octet-stream");
        using var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private static async Task<JsonElement> PlanAsync(HttpClient client, Guid item, Guid scan)
    {
        using var response = await PostAsync(client, "/api/v1/appliance-orders/plan", new { treatmentItemId = item, scanId = scan });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private async Task SeedAsync()
    {
        await using var scope = host.Services.CreateAsyncScope();
        await DemoSeed.ApplyAsync(scope.ServiceProvider, PmsTestHost.Password, CancellationToken.None);
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, string path, object body) =>
        PmsTestHost.SendVerifiedAsync(client, HttpMethod.Post, path, body);

    private static Guid Id(int group, int number) => Guid.Parse($"da100000-0000-4000-8{group:x3}-{number:D12}");
}
