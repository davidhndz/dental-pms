using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DentalPMS.Api.Features.Clinical;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace DentalPMS.Tests;

public sealed class CompletionAndLedgerTests(PmsTestHost host) : IClassFixture<PmsTestHost>
{
    [Fact]
    public async Task PlannedCompletion_CreatesOneChargeAndChartRevision_WithConcurrentRetries()
    {
        using var desk = await host.SignInAsAsync("frontdesk");
        using var secondDesk = await host.SignInAsAsync("frontdesk");
        using var provider = await host.SignInAsAsync("provider");
        using var second = await host.SignInAsAsync("provider");
        using var wrongProvider = await host.SignInAsAsync("provider2");
        var patient = Id(7, 5);
        var (treatment, finding) = await PlanAsync(provider, desk, patient);
        var treatmentId = IdOf(treatment);
        var visit = await StartVisitAsync(desk, provider, patient, 9, treatmentId);
        var appointmentId = IdOf(visit);
        var plans = await provider.GetFromJsonAsync<JsonElement>($"/api/v1/patients/{patient}/treatment-plans");
        var current = Assert.Single(Assert.Single(plans.EnumerateArray()).GetProperty("items").EnumerateArray());
        var path = $"/api/v1/treatment-items/{treatmentId}/complete";
        var request = new
        {
            requestId = Guid.NewGuid(),
            appointmentId,
            expectedVersion = current.GetProperty("version").GetGuid(),
            chartChange = new { confirmed = true, condition = "ExistingRestoration", findingId = finding, note = "Synthetic restoration" }
        };

        using var forbidden = await SendAsync(desk, path, request);
        using var wrong = await SendAsync(wrongProvider, path, request);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, wrong.StatusCode);

        await using var scope = host.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
        var catalog = await database.Procedures.SingleAsync(item => item.Id == Id(10, 4));
        var originalFee = catalog.Fee;
        HttpResponseMessage[] attempts;
        try
        {
            catalog.Fee = 325m;
            await database.SaveChangesAsync();
            attempts = await Task.WhenAll(SendAsync(provider, path, request), SendAsync(second, path, request));
        }
        finally
        {
            catalog.Fee = originalFee;
            await database.SaveChangesAsync();
        }
        using var first = attempts[0];
        using var replay = attempts[1];
        first.EnsureSuccessStatusCode();
        replay.EnsureSuccessStatusCode();
        var result = await first.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(IdOf(result), IdOf(await replay.Content.ReadFromJsonAsync<JsonElement>()));
        Assert.Equal("250.00", result.GetProperty("fee").GetString());
        Assert.Equal(JsonValueKind.String, result.GetProperty("chargeId").ValueKind);
        using var unrelatedRetry = await SendAsync(provider, path,
            request with { chartChange = request.chartChange with { note = "Different request content" } });
        using var duplicateItem = await SendAsync(provider, path, request with { requestId = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.Conflict, unrelatedRetry.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, duplicateItem.StatusCode);

        var chart = await provider.GetFromJsonAsync<JsonElement>($"/api/v1/patients/{patient}/chart?tooth=30");
        Assert.Equal("ExistingRestoration", Assert.Single(chart.GetProperty("current").EnumerateArray()).GetProperty("condition").GetString());
        Assert.Equal("Completed", Assert.Single(chart.GetProperty("treatments").EnumerateArray()).GetProperty("status").GetString());
        var ledger = await desk.GetFromJsonAsync<JsonElement>($"/api/v1/patients/{patient}/ledger");
        Assert.Equal("250.00", ledger.GetProperty("balance").GetString());
        Assert.Single(ledger.GetProperty("entries").EnumerateArray());

        using var admin = await host.SignInAsAsync("admin");
        var beforePayment = (await admin.GetFromJsonAsync<JsonElement>("/api/v1/dashboard")).GetProperty("financial");

        var paymentRequest = new { requestId = Guid.NewGuid(), amount = "100.00", method = "Cash" };
        var payments = await Task.WhenAll(SendAsync(desk, $"/api/v1/patients/{patient}/payments", paymentRequest),
            SendAsync(secondDesk, $"/api/v1/patients/{patient}/payments", paymentRequest with { amount = "100" }));
        using var paid = payments[0];
        using var paidAgain = payments[1];
        paid.EnsureSuccessStatusCode();
        paidAgain.EnsureSuccessStatusCode();
        var paymentId = IdOf(await paid.Content.ReadFromJsonAsync<JsonElement>());
        Assert.Equal(paymentId, IdOf(await paidAgain.Content.ReadFromJsonAsync<JsonElement>()));
        Assert.Equal("150.00", await BalanceAsync(desk, patient));
        var afterPayment = (await admin.GetFromJsonAsync<JsonElement>("/api/v1/dashboard")).GetProperty("financial");
        Assert.Equal(beforePayment.GetProperty("production").GetString(), afterPayment.GetProperty("production").GetString());
        var beforeCollections = decimal.Parse(beforePayment.GetProperty("collections").GetString()!, CultureInfo.InvariantCulture);
        var afterCollections = decimal.Parse(afterPayment.GetProperty("collections").GetString()!, CultureInfo.InvariantCulture);
        Assert.Equal(100m, afterCollections - beforeCollections);
        var reversal = new { requestId = Guid.NewGuid(), reason = "Duplicate payment record" };
        var reversed = await PostAsync(desk, $"/api/v1/ledger/{paymentId}/reverse", reversal);
        Assert.Equal(IdOf(reversed), IdOf(await PostAsync(desk, $"/api/v1/ledger/{paymentId}/reverse", reversal)));
        using var secondReverse = await SendAsync(desk, $"/api/v1/ledger/{paymentId}/reverse", reversal with { requestId = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.Conflict, secondReverse.StatusCode);
        Assert.Equal("250.00", await BalanceAsync(desk, patient));

        Assert.Equal(1, await database.CompletedProcedures.CountAsync(item => item.TreatmentItemId == treatmentId));
        var immutable = await Assert.ThrowsAsync<PostgresException>(() => database.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE ledger_transaction SET amount = 1 WHERE id = {paymentId}"));
        Assert.Equal(PostgresErrorCodes.CheckViolation, immutable.SqlState);
    }

    [Fact]
    public async Task FailedCharge_RollsBackAcceptedTreatmentChartAndSameVisitAssociation()
    {
        using var desk = await host.SignInAsAsync("frontdesk");
        using var provider = await host.SignInAsAsync("provider");
        var patient = Id(7, 6);
        var (treatment, finding) = await PlanAsync(provider, desk, patient);
        var itemId = IdOf(treatment);
        var visit = await StartVisitAsync(desk, provider, patient, 11);
        await using var scope = host.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
        await database.Database.ExecuteSqlRawAsync("""
            CREATE FUNCTION reject_test_charge() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                IF NEW.type = 'ProcedureCharge' THEN RAISE EXCEPTION 'Test charge failure'; END IF;
                RETURN NEW;
            END $$;
            CREATE TRIGGER reject_test_charge BEFORE INSERT ON ledger_transaction
            FOR EACH ROW EXECUTE FUNCTION reject_test_charge();
            """);
        var path = $"/api/v1/treatment-items/{itemId}/complete";
        var request = new
        {
            requestId = Guid.NewGuid(),
            appointmentId = IdOf(visit),
            expectedVersion = treatment.GetProperty("version").GetGuid(),
            chartChange = new { confirmed = true, findingId = finding }
        };
        try
        {
            using var failed = await SendAsync(provider, path, request);
            Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
            Assert.False(await database.CompletedProcedures.AnyAsync(item => item.TreatmentItemId == itemId));
            Assert.False(await database.AppointmentTreatments.AnyAsync(item => item.TreatmentItemId == itemId));
            Assert.False(await database.ToothFindings.AnyAsync(item => item.SupersedesId == finding));
            Assert.Equal("0.00", await BalanceAsync(desk, patient));
        }
        finally
        {
            await database.Database.ExecuteSqlRawAsync("DROP TRIGGER reject_test_charge ON ledger_transaction; DROP FUNCTION reject_test_charge();");
        }

        var retried = await PostAsync(provider, path, request);
        Assert.Equal(JsonValueKind.String, retried.GetProperty("chargeId").ValueKind);
        Assert.Equal("250.00", await BalanceAsync(desk, patient));
        Assert.True(await database.ToothFindings.AnyAsync(item => item.SupersedesId == finding && item.Resolved));
    }

    [Fact]
    public async Task ZeroFeeUnplannedProcedure_HasNoCharge_AndLedgerCanShowCredit()
    {
        using var desk = await host.SignInAsAsync("frontdesk");
        using var provider = await host.SignInAsAsync("provider");
        var patient = Id(7, 7);
        var visit = await StartVisitAsync(desk, provider, patient, 13);
        var completed = await PostAsync(provider, $"/api/v1/appointments/{IdOf(visit)}/performed-procedures",
            new { requestId = Guid.NewGuid(), catalogId = Id(10, 9) });
        Assert.Equal("0.00", completed.GetProperty("fee").GetString());
        Assert.Equal(JsonValueKind.Null, completed.GetProperty("chargeId").ValueKind);
        using var denied = await provider.GetAsync($"/api/v1/patients/{patient}/ledger");
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using var bad = await SendAsync(desk, $"/api/v1/patients/{patient}/payments",
            new { requestId = Guid.NewGuid(), amount = "1.001", method = "Cash" });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        await PostAsync(desk, $"/api/v1/patients/{patient}/adjustments",
            new { requestId = Guid.NewGuid(), type = "CreditAdjustment", amount = "12.34", reason = "Synthetic account credit" });
        Assert.Equal("-12.34", await BalanceAsync(desk, patient));
    }

    private static async Task<(JsonElement Treatment, Guid Finding)> PlanAsync(HttpClient provider, HttpClient desk, Guid patient)
    {
        var finding = await PostAsync(provider, $"/api/v1/patients/{patient}/findings",
            new { toothNumber = 30, condition = "Decay", surfaces = new[] { "Occlusal" } });
        var plan = await PostAsync(provider, "/api/v1/treatment-plans", new { patientId = patient, name = "Synthetic completion plan" });
        var item = await PostAsync(provider, $"/api/v1/treatment-plans/{IdOf(plan)}/items",
            new { catalogId = Id(10, 4), findingId = IdOf(finding), toothNumber = 30, surfaces = new[] { "Occlusal" } });
        var accepted = await PostAsync(desk, $"/api/v1/treatment-items/{IdOf(item)}/accept",
            new { expectedVersion = item.GetProperty("version").GetGuid() });
        return (accepted, IdOf(finding));
    }

    private static async Task<JsonElement> StartVisitAsync(HttpClient desk, HttpClient provider, Guid patient, int hour, Guid? treatment = null)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("America/Los_Angeles");
        var today = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, zone).Date;
        var local = today.AddDays(8 - (int)today.DayOfWeek).AddHours(hour);
        var scheduled = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), zone).ToString("O");
        var booked = await PostAsync(desk, "/api/v1/appointments", new
        {
            patientId = patient,
            providerId = Id(4, 1),
            operatoryId = Id(6, 1),
            appointmentTypeId = Id(9, 1),
            scheduledStart = scheduled,
            treatmentItemIds = treatment is Guid item ? new[] { item } : []
        });
        var path = $"/api/v1/appointments/{IdOf(booked)}";
        var checkedIn = await PostAsync(desk, path + "/check-in", new { expectedVersion = booked.GetProperty("version").GetGuid() });
        return await PostAsync(provider, path + "/start", new { expectedVersion = checkedIn.GetProperty("version").GetGuid() });
    }

    private static async Task<string?> BalanceAsync(HttpClient client, Guid patient) =>
        (await client.GetFromJsonAsync<JsonElement>($"/api/v1/patients/{patient}/ledger")).GetProperty("balance").GetString();

    private static Guid IdOf(JsonElement element) => element.GetProperty("id").GetGuid();
    private static Guid Id(int group, int number) => Guid.Parse($"da100000-0000-4000-8{group:x3}-{number:D12}");

    private static Task<HttpResponseMessage> SendAsync(HttpClient client, string path, object request) =>
        PmsTestHost.SendVerifiedAsync(client, HttpMethod.Post, path, request);

    private static async Task<JsonElement> PostAsync(HttpClient client, string path, object request)
    {
        using var response = await SendAsync(client, path, request);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
}
