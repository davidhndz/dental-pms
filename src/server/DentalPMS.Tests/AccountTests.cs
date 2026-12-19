using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DentalPMS.Api.Features.Billing;
using Xunit;

namespace DentalPMS.Tests;

public sealed class AccountTests(PmsTestHost host) : IClassFixture<PmsTestHost>
{
    private static readonly TimeZoneInfo Utc = TimeZoneInfo.Utc;
    private static readonly DateOnly Today = new(2026, 12, 19);
    private static DateTimeOffset DaysAgo(int days) => new DateTimeOffset(Today.ToDateTime(new TimeOnly(12, 0)), TimeSpan.Zero).AddDays(-days);

    private static AccountEntry Row(LedgerKind type, decimal amount, int daysAgo, decimal insurance = 0,
        PaymentMethod? method = null, Guid? reference = null, Guid? id = null) =>
        new(id ?? Guid.NewGuid(), type, amount, insurance, method, reference, DaysAgo(daysAgo));

    [Fact]
    public void Balance_SplitsIntoInsuranceAndPatient_AndAgesThePatientShare()
    {
        var summary = AccountMath.Summarize(
        [
            Row(LedgerKind.ProcedureCharge, 1000m, 100, insurance: 600m), // patient share 400, 90+ days
            Row(LedgerKind.DebitAdjustment, 50m, 45), // 31-60
            Row(LedgerKind.ProcedureCharge, 200m, 5, insurance: 160m), // patient share 40, current
            Row(LedgerKind.Payment, 150m, 10, method: PaymentMethod.Card) // pays the oldest first
        ], Today, Utc);

        Assert.Equal(1100m, summary.Balance);
        Assert.Equal(760m, summary.InsurancePending);
        Assert.Equal(340m, summary.PatientPortion);
        Assert.Equal(250m, summary.Over90);
        Assert.Equal(50m, summary.Days31To60);
        Assert.Equal(40m, summary.Current);
    }

    [Fact]
    public void InsurancePayments_ReducePending_AndAReversalRestoresIt()
    {
        var paid = Guid.NewGuid();
        var rows = new List<AccountEntry>
        {
            Row(LedgerKind.ProcedureCharge, 1000m, 20, insurance: 600m),
            Row(LedgerKind.Payment, 600m, 10, method: PaymentMethod.Insurance, id: paid)
        };
        var after = AccountMath.Summarize(rows, Today, Utc);
        Assert.Equal(0m, after.InsurancePending);
        Assert.Equal(400m, after.PatientPortion);

        rows.Add(Row(LedgerKind.PaymentReversal, 600m, 2, reference: paid));
        var reversed = AccountMath.Summarize(rows, Today, Utc);
        Assert.Equal(600m, reversed.InsurancePending);
        Assert.Equal(400m, reversed.PatientPortion);

        // Insurance paying more than expected lowers what the patient owes.
        var over = AccountMath.Summarize(
            [Row(LedgerKind.ProcedureCharge, 1000m, 20, insurance: 600m), Row(LedgerKind.Payment, 700m, 5, method: PaymentMethod.Insurance)],
            Today, Utc);
        Assert.Equal(0m, over.InsurancePending);
        Assert.Equal(300m, over.PatientPortion);
        Assert.Equal(300m, over.Current);
    }

    [Fact]
    public void Installments_ArePaidOldestFirst_AndLateOnesAreOverdue()
    {
        var schedule = AccountMath.Schedule(1000m, 3, Today.AddMonths(-2), 400m, Today);
        Assert.Equal([333.33m, 333.33m, 333.34m], schedule.Select(item => item.Amount));
        Assert.Equal(["Paid", "Overdue", "Due"], schedule.Select(item => item.Status));
        Assert.Equal(66.67m, schedule[1].Paid);
    }

    [Fact]
    public async Task Family_SharesOneAccount_AndGuarantorsAreOneLevel()
    {
        using var desk = await host.SignInAsAsync("frontdesk");
        Guid parent = Id(7, 8), child = Id(7, 9), other = Id(7, 10);

        var family = await PutAsync(desk, $"/api/v1/patients/{child}/guarantor", new { guarantorId = parent });
        Assert.Equal(parent, family.GetProperty("guarantorId").GetGuid());
        Assert.Equal(2, family.GetProperty("members").GetArrayLength());

        // The guarantor cannot have a guarantor while paying for others, and nobody can point at a dependant.
        using var chained = await Send(desk, HttpMethod.Put, $"/api/v1/patients/{parent}/guarantor", new { guarantorId = other });
        Assert.Equal(HttpStatusCode.BadRequest, chained.StatusCode);
        using var toDependant = await Send(desk, HttpMethod.Put, $"/api/v1/patients/{other}/guarantor", new { guarantorId = child });
        Assert.Equal(HttpStatusCode.BadRequest, toDependant.StatusCode);
        using var self = await Send(desk, HttpMethod.Put, $"/api/v1/patients/{other}/guarantor", new { guarantorId = other });
        Assert.Equal(HttpStatusCode.BadRequest, self.StatusCode);

        await PostAsync(desk, $"/api/v1/patients/{child}/adjustments",
            new { requestId = Guid.NewGuid(), amount = "120.00", type = "DebitAdjustment", reason = "Synthetic balance" });
        var fromChild = await desk.GetFromJsonAsync<JsonElement>($"/api/v1/patients/{child}/family");
        Assert.Equal("120.00", fromChild.GetProperty("account").GetProperty("patientPortion").GetString());

        var statement = await desk.GetFromJsonAsync<JsonElement>($"/api/v1/patients/{child}/statement");
        Assert.Equal("120.00", statement.GetProperty("amountDue").GetString());
        Assert.Contains(statement.GetProperty("activity").EnumerateArray(),
            line => line.GetProperty("description").GetString() == "Synthetic balance");

        var aging = await desk.GetFromJsonAsync<JsonElement>("/api/v1/billing/aging");
        Assert.Contains(aging.GetProperty("accounts").EnumerateArray(),
            account => account.GetProperty("guarantorId").GetGuid() == parent && account.GetProperty("members").GetInt32() == 2);

        using var provider = await host.SignInAsAsync("provider");
        using var denied = await provider.GetAsync($"/api/v1/patients/{child}/family");
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
    }

    [Fact]
    public async Task PaymentPlan_TracksPaymentsMadeAfterItStarted()
    {
        using var desk = await host.SignInAsAsync("frontdesk");
        var patient = Id(7, 11);
        await PostAsync(desk, $"/api/v1/patients/{patient}/payments",
            new { requestId = Guid.NewGuid(), amount = "50.00", method = "Cash", date = (string?)null });

        var plan = await PostAsync(desk, $"/api/v1/patients/{patient}/payment-plans",
            new { amount = "300.00", months = 3, firstDue = (string?)null, description = "Synthetic crown share" });
        Assert.Equal("0.00", plan.GetProperty("paid").GetString());
        Assert.Equal(3, plan.GetProperty("installments").GetArrayLength());

        await PostAsync(desk, $"/api/v1/patients/{patient}/payments",
            new { requestId = Guid.NewGuid(), amount = "100.00", method = "Card", date = (string?)null });
        var plans = await desk.GetFromJsonAsync<JsonElement>($"/api/v1/patients/{patient}/payment-plans");
        var tracked = Assert.Single(plans.EnumerateArray());
        Assert.Equal("100.00", tracked.GetProperty("paid").GetString());
        Assert.Equal("Paid", tracked.GetProperty("installments")[0].GetProperty("status").GetString());

        using var invalid = await Send(desk, HttpMethod.Post, $"/api/v1/patients/{patient}/payment-plans",
            new { amount = "300.00", months = 0, firstDue = (string?)null, description = "x" });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        using var cancel = await Send(desk, HttpMethod.Post, $"/api/v1/payment-plans/{tracked.GetProperty("id").GetGuid()}/cancel", new { });
        Assert.Equal(HttpStatusCode.NoContent, cancel.StatusCode);
        var ledger = await desk.GetFromJsonAsync<JsonElement>($"/api/v1/patients/{patient}/ledger");
        Assert.Equal("-150.00", ledger.GetProperty("account").GetProperty("patientPortion").GetString());
    }

    private static Guid Id(int group, int number) => Guid.Parse($"da100000-0000-4000-8{group:x3}-{number:D12}");

    private static Task<HttpResponseMessage> Send(HttpClient client, HttpMethod method, string path, object body) =>
        PmsTestHost.SendVerifiedAsync(client, method, path, body);

    private static async Task<JsonElement> PostAsync(HttpClient client, string path, object body)
    {
        using var response = await Send(client, HttpMethod.Post, path, body);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<JsonElement> PutAsync(HttpClient client, string path, object body)
    {
        using var response = await Send(client, HttpMethod.Put, path, body);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
}
