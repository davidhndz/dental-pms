using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DentalPMS.Api.Features.Billing;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Features.Treatments;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DentalPMS.Tests;

public sealed class ClaimsTests(PmsTestHost host) : IClassFixture<PmsTestHost>
{
    private static readonly Guid Patient = Guid.Parse("da100000-0000-4000-8007-000000000011");

    [Fact]
    public async Task CompletedWork_BecomesAClaim_ThatIsScrubbedSentPaidAndPassedToTheSecondaryPlan()
    {
        using var desk = await host.SignInAsAsync("frontdesk");
        var carrier = await Post(desk, "/api/v1/insurance/carriers",
            new { name = "Claims Mutual", payerId = "clm01", phone = (string?)null, active = true, expectedVersion = (Guid?)null });
        var plan = await Post(desk, "/api/v1/insurance/plans", new
        {
            carrierId = carrier.GetProperty("id").GetGuid(),
            name = "Claims Group",
            groupNumber = "CG-1",
            annualMaximum = 2000m,
            deductible = 0m,
            preventivePercent = 100,
            basicPercent = 80,
            majorPercent = 50,
            feeScheduleId = (Guid?)null,
            limits = Array.Empty<object>(),
            active = true,
            expectedVersion = (Guid?)null
        });
        var planId = plan.GetProperty("id").GetGuid();
        await Post(desk, $"/api/v1/patients/{Patient}/coverage", Coverage(planId, "Primary", "C-11"));
        await Post(desk, $"/api/v1/patients/{Patient}/coverage", Coverage(planId, "Secondary", "C-20"));

        Guid crown, cleaning;
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
            var now = DateTimeOffset.UtcNow.AddDays(-1);
            var visit = new Appointment
            {
                Id = Guid.NewGuid(),
                PatientId = Patient,
                ProviderId = Id(4, 1),
                OperatoryId = Id(6, 3),
                AppointmentTypeId = Id(9, 3),
                ScheduledStart = now,
                ScheduledEnd = now.AddHours(1)
            };
            visit.Initialize(null, now);
            database.Appointments.Add(visit);
            var staff = await database.Staff.Select(item => item.Id).FirstAsync();
            cleaning = Charge(database, visit, staff, "D1110", "Adult cleaning", null, 110m, 110m, now);
            crown = Charge(database, visit, staff, "D2740", "Ceramic crown", 3, 1200m, 600m, now);
            // A visit tomorrow, so eligibility has something to check.
            var next = new Appointment
            {
                Id = Guid.NewGuid(),
                PatientId = Patient,
                ProviderId = Id(4, 1),
                OperatoryId = Id(6, 3),
                AppointmentTypeId = Id(9, 1),
                ScheduledStart = DateTimeOffset.UtcNow.AddHours(30),
                ScheduledEnd = DateTimeOffset.UtcNow.AddHours(30.5)
            };
            next.Initialize(null, now);
            database.Appointments.Add(next);
            await database.SaveChangesAsync();
        }

        using var billing = await host.SignInAsAsync("billing");
        using (await Post2(billing, "/api/v1/claims/build", new { })) { }
        var page = await billing.GetFromJsonAsync<JsonElement>($"/api/v1/claims?patientId={Patient}");
        var claim = Assert.Single(page.GetProperty("claims").EnumerateArray());
        Assert.Equal("Draft", claim.GetProperty("status").GetString());
        Assert.Equal(2, claim.GetProperty("lines").GetArrayLength());
        Assert.Contains(claim.GetProperty("issues").EnumerateArray(),
            issue => issue.GetProperty("text").GetString()!.Contains("X-ray") && !issue.GetProperty("blocking").GetBoolean());
        // Building again queues nothing twice.
        using (await Post2(billing, "/api/v1/claims/build", new { })) { }
        Assert.Single((await billing.GetFromJsonAsync<JsonElement>($"/api/v1/claims?patientId={Patient}")).GetProperty("claims").EnumerateArray());

        var claimId = claim.GetProperty("id").GetGuid();
        using (await Post2(billing, "/api/v1/claims/send", new { ids = new[] { claimId } })) { }
        using (var received = await Post2(billing, "/api/v1/claims/receive", new { }))
            Assert.Equal(1, (await received.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("review").GetInt32());
        // The crown was denied for the missing X-ray, so a person reviews it, then accepts what was paid.
        using (var accepted = await Post2(billing, $"/api/v1/claims/{claimId}/accept", new { }))
            Assert.Equal(HttpStatusCode.NoContent, accepted.StatusCode);

        var claims = (await billing.GetFromJsonAsync<JsonElement>($"/api/v1/claims?patientId={Patient}")).GetProperty("claims")
            .EnumerateArray().ToList();
        Assert.Contains(claims, item => item.GetProperty("id").GetGuid() == claimId && item.GetProperty("status").GetString() == "Paid");
        var secondary = Assert.Single(claims, item => item.GetProperty("rank").GetString() == "Secondary");
        Assert.Equal("600.00", secondary.GetProperty("estimate").GetString());
        await Settled(cleaning, 110m);
        await Settled(crown, 600m);

        var secondaryId = secondary.GetProperty("id").GetGuid();
        using (await PmsTestHost.SendVerifiedAsync(billing, HttpMethod.Put, $"/api/v1/claims/{secondaryId}/attachment",
                   new { note = "Pre-op X-ray attached" })) { }
        using (await Post2(billing, "/api/v1/claims/send", new { ids = new[] { secondaryId } })) { }
        using (await Post2(billing, "/api/v1/claims/receive", new { })) { }
        using (await Post2(billing, $"/api/v1/claims/{secondaryId}/accept", new { })) { }
        // The secondary paid 90% of its $600 estimate; the remaining $60 moves to the patient.
        await Settled(crown, 540m);

        using (await Post2(billing, "/api/v1/eligibility/run", new { })) { }
        var exceptions = await billing.GetFromJsonAsync<JsonElement>("/api/v1/eligibility");
        Assert.Contains(exceptions.EnumerateArray(), item => item.GetProperty("patientId").GetGuid() == Patient &&
            item.GetProperty("summary").GetString()!.Contains("Member not found"));

        using var provider = await host.SignInAsAsync("provider");
        Assert.Equal(HttpStatusCode.Forbidden, (await provider.GetAsync("/api/v1/claims")).StatusCode);
    }

    private static Guid Charge(PmsDbContext database, Appointment visit, Guid staff, string code, string name, int? tooth,
        decimal fee, decimal estimate, DateTimeOffset at)
    {
        var procedure = new CompletedProcedure
        {
            Id = Guid.NewGuid(),
            PatientId = Patient,
            AppointmentId = visit.Id,
            ProviderId = visit.ProviderId,
            RecordedById = staff,
            CatalogId = Id(10, 1),
            ProcedureName = name,
            ProcedureCode = code,
            Fee = fee,
            ToothNumber = tooth,
            RequestId = Guid.NewGuid(),
            RequestFingerprint = "test",
            CompletedAt = at
        };
        database.CompletedProcedures.Add(procedure);
        var charge = new LedgerTransaction
        {
            Id = Guid.NewGuid(),
            PatientId = Patient,
            ProcedureId = procedure.Id,
            Type = LedgerKind.ProcedureCharge,
            Amount = fee,
            InsuranceEstimate = estimate,
            Description = $"{code} {name}",
            TransactionAt = at,
            RecordedAt = at,
            RecordedById = staff,
            RequestId = Guid.NewGuid(),
            RequestFingerprint = "test-" + code
        };
        database.LedgerTransactions.Add(charge);
        return charge.Id;
    }

    private async Task Settled(Guid charge, decimal expected)
    {
        await using var scope = host.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
        Assert.Equal(expected, (await database.ChargeSettlements.AsNoTracking().SingleAsync(item => item.ChargeId == charge)).Amount);
    }

    private static object Coverage(Guid planId, string rank, string member) => new
    {
        planId,
        rank,
        relationship = "Self",
        subscriberName = (string?)null,
        subscriberBirthDate = (string?)null,
        memberId = member,
        effectiveFrom = (string?)null,
        usedThisYear = 0m,
        deductibleMet = 0m,
        expectedVersion = (Guid?)null
    };

    private static async Task<JsonElement> Post(HttpClient client, string path, object request)
    {
        using var response = await PmsTestHost.SendVerifiedAsync(client, HttpMethod.Post, path, request);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static Task<HttpResponseMessage> Post2(HttpClient client, string path, object body) =>
        PmsTestHost.SendVerifiedAsync(client, HttpMethod.Post, path, body);

    private static Guid Id(int group, int number) => Guid.Parse($"da100000-0000-4000-8{group:x3}-{number:D12}");
}
