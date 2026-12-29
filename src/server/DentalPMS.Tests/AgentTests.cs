using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using DentalPMS.Api.Features.Agents;
using DentalPMS.Api.Features.Manufacturing;
using DentalPMS.Api.Features.Presentation.Agent;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DentalPMS.Tests;

public sealed class AgentTests(PmsTestHost host) : IClassFixture<PmsTestHost>
{
    private sealed class TestClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; }
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class FakeModel(string json) : IAgentModel
    {
        public string Name => "anthropic:fake";

        public Task<AgentModelAnswer> AskAsync(AgentPrompt prompt, CancellationToken token) =>
            Task.FromResult(new AgentModelAnswer(JsonDocument.Parse(json).RootElement.Clone(), 10, 5,
                [new TraceStep(prompt.ToolName, json)], null));
    }

    [Theory]
    [InlineData("Can I come Thursday afternoon instead?", IntentKind.Reschedule, "Thursday afternoon")]
    [InlineData("could we move my appointment to next week after 3", IntentKind.Reschedule, "next week after 3 PM")]
    [InlineData("Is Friday morning possible?", IntentKind.Reschedule, "Friday morning")]
    [InlineData("I need to reschedule", IntentKind.Reschedule, "another time")]
    [InlineData("Can I do tomorrow?", IntentKind.Reschedule, "tomorrow")]
    [InlineData("any openings on mon or wed before 10am", IntentKind.Reschedule, "Monday or Wednesday before 10 AM")]
    [InlineData("Hi I think I am not going to be able to make it until 3pm is there a space available", IntentKind.Reschedule, "after 3 PM")]
    [InlineData("I won't be able to make it until 4, anything later?", IntentKind.Reschedule, "after 4 PM")]
    [InlineData("I'm only free until 11am, can I come in on Monday?", IntentKind.Reschedule, "Monday before 11 AM")]
    [InlineData("Please cancel my appointment", IntentKind.Cancel, null)]
    [InlineData("Sorry, I can't make it", IntentKind.Cancel, null)]
    [InlineData("I can't make it Tuesday, can I come Thursday?", IntentKind.Reschedule, "Tuesday or Thursday")]
    [InlineData("Running about 10 min late", IntentKind.RunningLate, null)]
    [InlineData("stuck in traffic, be there in 20 minutes", IntentKind.RunningLate, null)]
    [InlineData("Sounds good, see you then", IntentKind.Confirm, null)]
    [InlineData("What's my balance?", IntentKind.Question, null)]
    [InlineData("Thanks!", IntentKind.Other, null)]
    public void Rules_ReadCommonTexts(string text, IntentKind kind, string? preference)
    {
        var intent = RuleIntentParser.Parse(text);
        Assert.Equal(kind, intent.Kind);
        if (preference is not null) Assert.Equal(preference, intent.Describe());
    }

    [Fact]
    public void Rules_ReadMinutesLate_AndStayUnsureAboutUnrelatedChanges()
    {
        Assert.Equal(20, RuleIntentParser.Parse("stuck in traffic, be there in 20 minutes").MinutesLate);
        Assert.Equal(30, RuleIntentParser.Parse("Running half an hour late").MinutesLate);
        // An impossible hour is ignored rather than breaking the reading.
        Assert.Null(RuleIntentParser.Parse("can we move it to after 30?").AfterHour);
        var address = RuleIntentParser.Parse("I need to change my address");
        Assert.Equal(IntentKind.Reschedule, address.Kind);
        Assert.False(address.Confident);
        Assert.True(RuleIntentParser.Parse("Can I change my appointment?").Confident);
    }

    [Theory]
    [InlineData("Hi {first_name}, we've moved your visit to Thu Mar 4 at 2:00 PM.", null)]
    [InlineData("Hi {first_name}, we've moved your visit to Thu Mar 4 at 3:00 PM.", "exactly")]
    [InlineData("Hi {first_name}, we've moved your visit to Thu Mar 4 at 2:00 PM, or Friday if you like.", "Friday")]
    [InlineData("Hi {first_name}, Thu Mar 4 at 2:00 PM. It's only $20!", "money")]
    [InlineData("Hi {first_name}, Thu Mar 4 at 2:00 PM. We guarantee a perfect fit.", "guarantee")]
    [InlineData("Hi {name}, Thu Mar 4 at 2:00 PM.", "placeholder")]
    [InlineData("Hi {first_name}, Thu Mar 4 at 2:00 PM, or 4:30 PM works too.", "time")]
    public void ReplyGuard_HoldsTheTextToThePlannedTime(string text, string? problem)
    {
        var found = ReplyGuard.Problem(text, "Thu Mar 4 at 2:00 PM");
        if (problem is null) Assert.Null(found);
        else Assert.Contains(problem, found, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void IntentReader_RejectsValuesOutsideTheList_AndScrubsNamesAndNumbers()
    {
        Assert.Null(MessageIntentReader.Convert(JsonDocument.Parse(
            """{"intent":"book_massage","days":[],"time_of_day":"any","tomorrow":false,"week_offset":0,"confident":true}""").RootElement));
        var good = MessageIntentReader.Convert(JsonDocument.Parse(
            """{"intent":"reschedule","days":["thursday"],"time_of_day":"afternoon","after_hour":null,"tomorrow":false,"week_offset":0,"confident":true}""").RootElement);
        Assert.Equal("Thursday afternoon", good!.Describe());
        var scrubbed = MessageIntentReader.Scrub("Hi it's Elena Petrov, call 555-123-4567 or elena@example.com", "Elena", "Petrov");
        Assert.DoesNotContain("Elena", scrubbed);
        Assert.DoesNotContain("555", scrubbed);
        Assert.DoesNotContain("example.com", scrubbed);
    }

    [Fact]
    public async Task Wording_FromTheModelWithAnInventedTime_IsRejectedAndTheTemplateIsUsed()
    {
        await using var scope = host.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Agent:Provider"] = "anthropic",
            ["ANTHROPIC_API_KEY"] = "ANTHROPIC-KEY-FOR-TESTS"
        }).Build();
        var facts = new WordingFacts("message-triage", "The patient asked to move their visit.", "Template reason.",
            [new WordingOption("a", "Move the visit", "Thu Mar 4 at 2:00 PM", "Hi {first_name}, moved to Thu Mar 4 at 2:00 PM.")]);

        var invented = new AgentWording(new AgentModelRunner(new FakeModel(
            """{"reason":"Moved.","replies":[{"key":"a","text":"Hi {first_name}, see you Thu Mar 4 at 2:00 PM or Friday at 9:00 AM."}]}"""),
            database, configuration, TimeProvider.System, NullLogger<AgentModelRunner>.Instance));
        var rejected = await invented.WriteAsync(facts, CancellationToken.None);
        Assert.Equal(AgentModelRunner.Rules, rejected.WrittenBy);
        Assert.Equal("Hi {first_name}, moved to Thu Mar 4 at 2:00 PM.", rejected.Replies["a"]);
        var run = await database.AgentRuns.AsNoTracking().SingleAsync(item => item.Id == rejected.RunId);
        Assert.Equal("Rejected", run.Outcome);

        var good = new AgentWording(new AgentModelRunner(new FakeModel(
            """{"reason":"The patient asked for Thursday; this opening matches.","replies":[{"key":"a","text":"Hi {first_name}, you're set for Thu Mar 4 at 2:00 PM."}]}"""),
            database, configuration, TimeProvider.System, NullLogger<AgentModelRunner>.Instance));
        var used = await good.WriteAsync(facts, CancellationToken.None);
        Assert.Equal("anthropic:fake", used.WrittenBy);
        Assert.Equal("Hi {first_name}, you're set for Thu Mar 4 at 2:00 PM.", used.Replies["a"]);
    }

    [Fact]
    public async Task NextWeekText_BecomesAProposalForNextWeek()
    {
        // Monday 15 March 2027, noon in the practice; the visit is Wednesday. "Next week" searches from local midnight,
        // which once reached the database with a -07:00 offset and failed, so no suggestion was made.
        var clock = new TestClock { Now = new DateTimeOffset(2027, 3, 15, 19, 0, 0, TimeSpan.Zero) };
        var patient = Id(7, 11);
        var zone = await ZoneAsync();
        await BookAsync(patient, clock.Now.AddDays(2), clock.Now);

        using var desk = await host.SignInAsAsync("frontdesk", clock);
        using var admin = await host.SignInAsAsync("admin", clock);
        using (var consent = await PmsTestHost.SendVerifiedAsync(desk, HttpMethod.Put, $"/api/v1/patients/{patient}/contact-preferences",
                   new { textConsent = true, emailConsent = false, source = "Asked at the desk" }))
            consent.EnsureSuccessStatusCode();

        const string text = "Hi I wont be able to make it on wednesday could we schedule something for next week?";
        using (await Post(desk, $"/api/v1/patients/{patient}/messages/simulate-reply", new { body = text })) { }
        using (var run = await Post(admin, "/api/v1/agent/run", new { }))
            Assert.Equal(1, (await run.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("schedule").GetInt32());

        var proposal = await OpenAsync(desk, patient);
        var options = proposal.GetProperty("options").EnumerateArray().ToList();
        Assert.NotEmpty(options);
        var nextMonday = new DateTime(2027, 3, 22);
        foreach (var option in options)
        {
            var start = TimeZoneInfo.ConvertTime(option.GetProperty("steps")[0].GetProperty("start").GetDateTimeOffset(), zone);
            Assert.True(start.DateTime >= nextMonday, $"{start} is not next week");
        }
    }

    [Fact]
    public async Task PatientText_BecomesARescheduleProposal_ThatStaffApplyWithOneClick()
    {
        // Monday 1 March 2027, 8 AM in the practice; the visit is Wednesday at 9 AM.
        var clock = new TestClock { Now = new DateTimeOffset(2027, 3, 1, 16, 0, 0, TimeSpan.Zero) };
        var patient = Id(7, 10);
        var zone = await ZoneAsync();
        var visitId = await BookAsync(patient, clock.Now.AddDays(2).AddHours(1), clock.Now);

        using var desk = await host.SignInAsAsync("frontdesk", clock);
        using var admin = await host.SignInAsAsync("admin", clock);
        using (var consent = await PmsTestHost.SendVerifiedAsync(desk, HttpMethod.Put, $"/api/v1/patients/{patient}/contact-preferences",
                   new { textConsent = true, emailConsent = false, source = "Asked at the desk" }))
            consent.EnsureSuccessStatusCode();

        using (await Post(desk, $"/api/v1/patients/{patient}/messages/simulate-reply", new { body = "Can I come Thursday afternoon instead?" })) { }
        using (var run = await Post(admin, "/api/v1/agent/run", new { }))
            Assert.Equal(1, (await run.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("schedule").GetInt32());

        var proposal = await OpenAsync(desk, patient);
        Assert.Equal("ScheduleChange", proposal.GetProperty("kind").GetString());
        Assert.Equal("rules", proposal.GetProperty("writtenBy").GetString());
        Assert.Equal("Can I come Thursday afternoon instead?", proposal.GetProperty("quote").GetString());
        var options = proposal.GetProperty("options").EnumerateArray().ToList();
        Assert.NotEmpty(options);
        foreach (var option in options)
        {
            var start = TimeZoneInfo.ConvertTime(option.GetProperty("steps")[0].GetProperty("start").GetDateTimeOffset(), zone);
            Assert.Equal(DayOfWeek.Thursday, start.DayOfWeek);
            Assert.True(start.Hour >= 12);
            Assert.Contains(option.GetProperty("when").GetString()!, option.GetProperty("reply").GetString());
        }

        // A role that cannot manage the schedule cannot apply it.
        using (var billing = await host.SignInAsAsync("billing", clock))
        using (var refused = await Post(billing, $"/api/v1/agent/proposals/{proposal.GetProperty("id")}/apply",
                   new { version = proposal.GetProperty("version").GetGuid(), option = "a" }))
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);

        using (var applied = await Post(desk, $"/api/v1/agent/proposals/{proposal.GetProperty("id")}/apply",
                   new { version = proposal.GetProperty("version").GetGuid(), option = "a" }))
        {
            Assert.Equal(HttpStatusCode.OK, applied.StatusCode);
            var body = await applied.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("Applied", body.GetProperty("status").GetString());
            Assert.Contains("Text sent.", body.GetProperty("outcome").GetString());
        }

        await using (var scope = host.Services.CreateAsyncScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
            var visit = await database.Appointments.AsNoTracking().SingleAsync(item => item.Id == visitId);
            Assert.Equal(options[0].GetProperty("steps")[0].GetProperty("start").GetDateTimeOffset(), visit.ScheduledStart);
            var reply = await database.PatientMessages.AsNoTracking()
                .Where(item => item.PatientId == patient && item.Kind == "Update").SingleAsync();
            Assert.StartsWith("Hi ", reply.Body);
            Assert.DoesNotContain("{first_name}", reply.Body);
        }

        using (var again = await Post(desk, $"/api/v1/agent/proposals/{proposal.GetProperty("id")}/apply",
                   new { version = proposal.GetProperty("version").GetGuid(), option = "a" }))
            Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);

        // A second text; the visit then changes by hand before anyone applies the suggestion.
        using (await Post(desk, $"/api/v1/patients/{patient}/messages/simulate-reply", new { body = "Actually could I do Friday morning?" })) { }
        using (await Post(admin, "/api/v1/agent/run", new { })) { }
        var second = await OpenAsync(desk, patient);
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
            var visit = await database.Appointments.SingleAsync(item => item.Id == visitId);
            visit.MarkChanged(null, clock.Now);
            await database.SaveChangesAsync();
        }

        using (var stale = await Post(desk, $"/api/v1/agent/proposals/{second.GetProperty("id")}/apply",
                   new { version = second.GetProperty("version").GetGuid(), option = "a" }))
        {
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
            Assert.Equal("STALE_PROPOSAL", (await stale.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        }

        var closed = await desk.GetFromJsonAsync<JsonElement>($"/api/v1/agent/proposals/{second.GetProperty("id")}");
        Assert.Equal("Stale", closed.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Questions_AndRunningLateForAnotherDay_MakeNoProposal()
    {
        var clock = new TestClock { Now = new DateTimeOffset(2027, 3, 8, 16, 0, 0, TimeSpan.Zero) };
        var patient = Id(7, 11);
        await BookAsync(patient, clock.Now.AddDays(2), clock.Now);
        using var desk = await host.SignInAsAsync("frontdesk", clock);
        using var admin = await host.SignInAsAsync("admin", clock);
        using (await Post(desk, $"/api/v1/patients/{patient}/messages/simulate-reply", new { body = "Do you take my insurance?" })) { }
        using (await Post(desk, $"/api/v1/patients/{patient}/messages/simulate-reply", new { body = "Running 10 min late" })) { }
        using (var run = await Post(admin, "/api/v1/agent/run", new { }))
            Assert.Equal(0, (await run.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("schedule").GetInt32());

        await using var scope = host.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
        var outcomes = await database.AgentTriggers.AsNoTracking().Where(item => item.PatientId == patient).Select(item => item.Outcome).ToListAsync();
        Assert.Equal(2, outcomes.Count);
        Assert.All(outcomes, Assert.NotNull);
    }

    [Fact]
    public async Task FailedPrint_BeforeAnEarlyFitting_GetsARecoveryPlanThatMovesTheFittingAndReprints()
    {
        await SeedAsync();
        using var provider = await host.SignInAsAsync("provider");
        using var desk = await host.SignInAsAsync("frontdesk");
        using var admin = await host.SignInAsAsync("admin");
        var patient = Id(7, 5);
        var (jobId, visitId) = await OrderAsync(provider, desk, patient);

        // Fail the print and pull the fitting to 20 minutes from now, so the reprint cannot be ready for it.
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
            await FailAsync(database, jobId);
            var visit = await database.Appointments.SingleAsync(item => item.Id == visitId);
            var length = visit.ScheduledEnd - visit.ScheduledStart;
            visit.ScheduledStart = DateTimeOffset.UtcNow.AddMinutes(20);
            visit.ScheduledEnd = visit.ScheduledStart + length;
            visit.MarkChanged(null, DateTimeOffset.UtcNow);
            await database.SaveChangesAsync();
        }

        using (var run = await Post(admin, "/api/v1/agent/run", new { }))
            Assert.True((await run.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("recovery").GetInt32() >= 1);
        using (var rerun = await Post(admin, "/api/v1/agent/run", new { }))
            Assert.Equal(0, (await rerun.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("recovery").GetInt32());

        var proposal = await RecoveryAsync(desk, patient);
        var options = proposal.GetProperty("options").EnumerateArray().ToList();
        var first = options[0];
        Assert.Equal(["move", "reprint"], first.GetProperty("steps").EnumerateArray().Select(step => step.GetProperty("kind").GetString()));
        Assert.Equal("Reprint, keep the fitting time", options[^1].GetProperty("label").GetString());
        var newStart = first.GetProperty("steps")[0].GetProperty("start").GetDateTimeOffset();

        using (var applied = await Post(desk, $"/api/v1/agent/proposals/{proposal.GetProperty("id")}/apply",
                   new { version = proposal.GetProperty("version").GetGuid(), option = first.GetProperty("key").GetString() }))
            Assert.Equal(HttpStatusCode.OK, applied.StatusCode);

        await using (var scope = host.Services.CreateAsyncScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
            Assert.Equal(newStart, (await database.Appointments.AsNoTracking().SingleAsync(item => item.Id == visitId)).ScheduledStart);
            var failed = await database.PrintJobs.AsNoTracking().SingleAsync(item => item.Id == jobId);
            Assert.True(await database.PrintJobs.AnyAsync(item => item.FabricationRequirementId == failed.FabricationRequirementId &&
                item.AttemptNumber == failed.AttemptNumber + 1));
        }
    }

    [Fact]
    public async Task FailedPrint_WhenNoPrinterIsFreeAnyMore_LeavesTheFittingAndTextsNobody()
    {
        await SeedAsync();
        using var provider = await host.SignInAsAsync("provider");
        using var desk = await host.SignInAsAsync("frontdesk");
        using var admin = await host.SignInAsAsync("admin");
        var patient = Id(7, 8);
        var (jobId, visitId) = await OrderAsync(provider, desk, patient);
        DateTimeOffset fitting;
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
            await FailAsync(database, jobId);
            var visit = await database.Appointments.SingleAsync(item => item.Id == visitId);
            var length = visit.ScheduledEnd - visit.ScheduledStart;
            visit.ScheduledStart = fitting = DateTimeOffset.UtcNow.AddMinutes(20);
            visit.ScheduledEnd = visit.ScheduledStart + length;
            visit.MarkChanged(null, DateTimeOffset.UtcNow);
            (await database.Patients.SingleAsync(item => item.Id == patient)).Phone = "555-0111";
            await database.SaveChangesAsync();
        }

        using (var consent = await PmsTestHost.SendVerifiedAsync(desk, HttpMethod.Put, $"/api/v1/patients/{patient}/contact-preferences",
                   new { textConsent = true, emailConsent = false, source = "Asked at the desk" }))
            consent.EnsureSuccessStatusCode();
        using (await Post(admin, "/api/v1/agent/run", new { })) { }
        var proposal = await RecoveryAsync(desk, patient);
        var option = proposal.GetProperty("options")[0];
        Assert.Contains(option.GetProperty("steps").EnumerateArray(), step => step.GetProperty("kind").GetString() == "move");

        // Every printer goes out of service after the plan was drafted.
        const string outage = "Synthetic outage";
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
            foreach (var resource in await database.Printers.Select(item => item.ResourceId).ToListAsync())
                database.ResourceUnavailability.Add(new ResourceUnavailability
                {
                    Id = Guid.NewGuid(),
                    ResourceId = resource,
                    StartAt = DateTimeOffset.UtcNow.AddDays(-1),
                    EndAt = DateTimeOffset.UtcNow.AddDays(14),
                    Reason = outage
                });
            await database.SaveChangesAsync();
        }

        try
        {
            using var applied = await Post(desk, $"/api/v1/agent/proposals/{proposal.GetProperty("id")}/apply",
                new { version = proposal.GetProperty("version").GetGuid(), option = option.GetProperty("key").GetString() });
            Assert.Equal(HttpStatusCode.Conflict, applied.StatusCode);
            var after = await desk.GetFromJsonAsync<JsonElement>($"/api/v1/agent/proposals/{proposal.GetProperty("id")}");
            Assert.Equal("Failed", after.GetProperty("status").GetString());
            Assert.Contains("the fitting was not moved", after.GetProperty("outcome").GetString());
        }
        finally
        {
            await using var scope = host.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<PmsDbContext>().ResourceUnavailability.Where(item => item.Reason == outage)
                .ExecuteDeleteAsync();
        }

        await using (var scope = host.Services.CreateAsyncScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
            var visit = await database.Appointments.AsNoTracking().SingleAsync(item => item.Id == visitId);
            Assert.Equal(fitting.ToUnixTimeMilliseconds(), visit.ScheduledStart.ToUnixTimeMilliseconds());
            Assert.False(await database.PatientMessages.AnyAsync(item => item.PatientId == patient && item.Kind == "Update"));
        }
    }

    [Fact]
    public async Task FailedPrint_WithTimeBeforeTheFitting_OnlyReprints()
    {
        await SeedAsync();
        using var provider = await host.SignInAsAsync("provider");
        using var desk = await host.SignInAsAsync("frontdesk");
        using var admin = await host.SignInAsAsync("admin");
        var patient = Id(7, 6);
        var (jobId, _) = await OrderAsync(provider, desk, patient);
        await using (var scope = host.Services.CreateAsyncScope())
            await FailAsync(scope.ServiceProvider.GetRequiredService<PmsDbContext>(), jobId);

        using (await Post(admin, "/api/v1/agent/run", new { })) { }
        var proposal = await RecoveryAsync(desk, patient);
        var option = Assert.Single(proposal.GetProperty("options").EnumerateArray());
        Assert.Equal("reprint", Assert.Single(option.GetProperty("steps").EnumerateArray()).GetProperty("kind").GetString());
        Assert.Equal(JsonValueKind.Null, option.GetProperty("reply").ValueKind);
    }

    private async Task<(Guid JobId, Guid VisitId)> OrderAsync(HttpClient provider, HttpClient desk, Guid patient)
    {
        using var plan = await Post(provider, "/api/v1/treatment-plans", new { patientId = patient, name = "Synthetic appliance plan" });
        var planId = (await plan.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        using var item = await Post(provider, $"/api/v1/treatment-plans/{planId}/items", new { catalogId = Id(10, 11) });
        item.EnsureSuccessStatusCode();
        var itemId = (await item.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        using var csrf = JsonDocument.Parse(await desk.GetStringAsync("/api/v1/auth/csrf"));
        using var upload = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/patients/{patient}/scans?fileName=retainer.stl");
        upload.Headers.Add("X-CSRF-TOKEN", csrf.RootElement.GetProperty("token").GetString());
        upload.Content = new ByteArrayContent(Encoding.ASCII.GetBytes("solid synthetic\nendsolid synthetic\n"));
        upload.Content.Headers.ContentType = new("application/octet-stream");
        using var uploaded = await desk.SendAsync(upload);
        uploaded.EnsureSuccessStatusCode();
        var scan = (await uploaded.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        using var planned = await Post(desk, "/api/v1/appliance-orders/plan", new { treatmentItemId = itemId, scanId = scan });
        var orderPlan = await planned.Content.ReadFromJsonAsync<JsonElement>();
        using var confirmed = await Post(desk, $"/api/v1/appliance-orders/{orderPlan.GetProperty("id").GetGuid()}/confirm", new { });
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);

        await using var scope = host.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
        var found = await (from requirement in database.FabricationRequirements
                           join job in database.PrintJobs on requirement.Id equals job.FabricationRequirementId
                           where requirement.TreatmentItemId == itemId
                           select new { job.Id, requirement.DeliveryAppointmentId }).SingleAsync();
        return (found.Id, found.DeliveryAppointmentId!.Value);
    }

    /// <summary>What the printer simulator does when a print fails: the job fails and its holds are released.</summary>
    private static async Task FailAsync(PmsDbContext database, Guid jobId)
    {
        var now = DateTimeOffset.UtcNow;
        var job = await database.PrintJobs.SingleAsync(item => item.Id == jobId);
        job.Status = PrintJobStatus.Failed;
        job.OutcomeReason = "Synthetic resin tank fault";
        job.ActualPrintEndAt = now;
        job.MarkChanged(null, now);
        var tasks = await database.ProductionTasks.Where(task => task.PrintJobId == jobId).ToListAsync();
        foreach (var task in tasks.Where(task => task.Status != ProductionTaskStatus.Completed)) task.Status = ProductionTaskStatus.Cancelled;
        var ids = tasks.Select(task => (Guid?)task.Id).ToArray();
        foreach (var hold in await database.Reservations.Where(item => item.ReleasedAt == null && item.ProductionTaskId != null &&
                     ids.Contains(item.ProductionTaskId)).ToListAsync())
            hold.Release(now);
        await database.SaveChangesAsync();
    }

    private async Task<Guid> BookAsync(Guid patient, DateTimeOffset start, DateTimeOffset now)
    {
        await using var scope = host.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
        (await database.Patients.SingleAsync(item => item.Id == patient)).Phone = "555-0110";
        var visit = new Appointment
        {
            Id = Guid.NewGuid(),
            PatientId = patient,
            ProviderId = Id(4, 1),
            OperatoryId = Id(6, 1),
            AppointmentTypeId = Id(9, 1),
            ScheduledStart = start,
            ScheduledEnd = start.AddMinutes(30)
        };
        visit.Initialize(null, now);
        database.Appointments.Add(visit);
        await database.SaveChangesAsync();
        return visit.Id;
    }

    private async Task<TimeZoneInfo> ZoneAsync()
    {
        await using var scope = host.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
        return TimeZoneInfo.FindSystemTimeZoneById(await database.Practice.Select(item => item.Timezone).SingleAsync());
    }

    private static async Task<JsonElement> OpenAsync(HttpClient client, Guid patient)
    {
        var list = await client.GetFromJsonAsync<JsonElement>($"/api/v1/agent/proposals?status=Open&patientId={patient}");
        return Assert.Single(list.GetProperty("proposals").EnumerateArray());
    }

    private static async Task<JsonElement> RecoveryAsync(HttpClient client, Guid patient)
    {
        var list = await client.GetFromJsonAsync<JsonElement>(
            $"/api/v1/agent/proposals?status=Open&kind=ProductionRecovery&patientId={patient}");
        return Assert.Single(list.GetProperty("proposals").EnumerateArray());
    }

    private async Task SeedAsync()
    {
        await using var scope = host.Services.CreateAsyncScope();
        await DemoSeed.ApplyAsync(scope.ServiceProvider, PmsTestHost.Password, CancellationToken.None);
    }

    private static Task<HttpResponseMessage> Post(HttpClient client, string path, object body) =>
        PmsTestHost.SendVerifiedAsync(client, HttpMethod.Post, path, body);

    private static Guid Id(int group, int number) => Guid.Parse($"da100000-0000-4000-8{group:x3}-{number:D12}");
}
