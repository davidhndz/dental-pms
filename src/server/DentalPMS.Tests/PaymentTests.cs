using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DentalPMS.Api.Features.Payments;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DentalPMS.Tests;

public sealed class PaymentTests(PmsTestHost host) : IClassFixture<PmsTestHost>
{
    private static readonly Guid Patient = Guid.Parse("da100000-0000-4000-8007-000000000012");
    private static readonly Guid LinkPatient = Guid.Parse("da100000-0000-4000-8007-000000000009");
    private static readonly object Good = new { number = "4242 4242 4242 4242", expiry = "12/39", cvc = "123" };

    [Fact]
    public async Task DeskCard_PostsOnce_DeclinesPostNothing_AndTheNumberIsNeverKept()
    {
        using var desk = await host.SignInAsAsync("frontdesk");
        var requestId = Guid.NewGuid();
        var first = await Post(desk, $"/api/v1/patients/{Patient}/card-payments", new { requestId, amount = "45.00", card = Good });
        Assert.Equal("Paid", first.GetProperty("status").GetString());
        Assert.Equal("Visa •••• 4242", first.GetProperty("card").GetString());
        // The same request again (a double click) does not charge twice.
        var again = await Post(desk, $"/api/v1/patients/{Patient}/card-payments", new { requestId, amount = "45.00", card = Good });
        Assert.Equal(first.GetProperty("id").GetGuid(), again.GetProperty("id").GetGuid());

        var declined = await Post(desk, $"/api/v1/patients/{Patient}/card-payments", new
        {
            requestId = Guid.NewGuid(),
            amount = "20.00",
            card = new { number = "4000 0000 0000 0002", expiry = "12/39", cvc = "123" }
        });
        Assert.Equal("Declined", declined.GetProperty("status").GetString());
        using var badNumber = await PmsTestHost.SendVerifiedAsync(desk, HttpMethod.Post, $"/api/v1/patients/{Patient}/card-payments",
            new { requestId = Guid.NewGuid(), amount = "20.00", card = new { number = "4242 4242 4242 4241", expiry = "12/39", cvc = "123" } });
        Assert.Equal(HttpStatusCode.BadRequest, badNumber.StatusCode);

        await using var scope = host.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
        Assert.Equal(1, await database.LedgerTransactions.CountAsync(item => item.PatientId == Patient &&
            item.PaymentMethod == DentalPMS.Api.Features.Billing.PaymentMethod.Card));
        var stored = await database.CardPayments.AsNoTracking().Where(item => item.PatientId == Patient).ToListAsync();
        Assert.DoesNotContain(stored, item => JsonSerializer.Serialize(item).Contains("4242424242424242"));
    }

    [Fact]
    public async Task TextToPay_LinkTakesOnePayment()
    {
        using var desk = await host.SignInAsAsync("frontdesk");
        var link = await Post(desk, $"/api/v1/patients/{LinkPatient}/payment-links", new { amount = "80.00", text = false });
        var path = link.GetProperty("path").GetString()!;
        using var phone = host.CreateClient();
        var page = await phone.GetFromJsonAsync<JsonElement>($"/api/v1{path}");
        Assert.Equal("80.00", page.GetProperty("amount").GetString());
        Assert.Equal("Due", page.GetProperty("status").GetString());
        var paid = await Post(phone, $"/api/v1{path}", Good);
        Assert.Equal("Paid", paid.GetProperty("status").GetString());
        // Paying the same link again returns the receipt rather than charging again.
        var twice = await Post(phone, $"/api/v1{path}", Good);
        Assert.Equal(paid.GetProperty("id").GetGuid(), twice.GetProperty("id").GetGuid());
        Assert.Equal("Paid", (await phone.GetFromJsonAsync<JsonElement>($"/api/v1{path}")).GetProperty("status").GetString());

        using var provider = await host.SignInAsAsync("provider");
        using var refused = await PmsTestHost.SendVerifiedAsync(provider, HttpMethod.Post, $"/api/v1/patients/{LinkPatient}/payment-links",
            new { amount = "1.00", text = false });
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
    }

    [Fact]
    public async Task PayLink_TwoSubmitsAtOnce_ChargeOnce()
    {
        var patient = Guid.Parse("da100000-0000-4000-8007-000000000008");
        using var desk = await host.SignInAsAsync("frontdesk");
        var link = await Post(desk, $"/api/v1/patients/{patient}/payment-links", new { amount = "33.00", text = false });
        var path = $"/api/v1{link.GetProperty("path").GetString()}";
        using var first = host.CreateClient();
        using var second = host.CreateClient();
        var results = await Task.WhenAll(Post(first, path, Good), Post(second, path, Good));
        Assert.All(results, item => Assert.Equal("Paid", item.GetProperty("status").GetString()));

        await using var scope = host.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
        Assert.Equal(1, await database.LedgerTransactions.CountAsync(item => item.PatientId == patient &&
            item.PaymentMethod == DentalPMS.Api.Features.Billing.PaymentMethod.Card));
    }

    [Fact]
    public void CardChecks_CatchTyposAndExpiredCards()
    {
        var now = new DateTimeOffset(2027, 6, 15, 0, 0, 0, TimeSpan.Zero);
        Assert.Null(PaymentService.Invalid(new CardDetails("4242424242424242", "06/27", "123"), now, out _));
        Assert.NotNull(PaymentService.Invalid(new CardDetails("4242424242424242", "05/27", "123"), now, out _));
        Assert.NotNull(PaymentService.Invalid(new CardDetails("4242424242424242", "13/27", "123"), now, out _));
        Assert.NotNull(PaymentService.Invalid(new CardDetails("4242424242424242", "06/27", "12"), now, out _));
    }

    private static async Task<JsonElement> Post(HttpClient client, string path, object body)
    {
        using var response = await PmsTestHost.SendVerifiedAsync(client, HttpMethod.Post, path, body);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
}
