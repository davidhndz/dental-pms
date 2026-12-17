using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DentalPMS.Api.Features.Patients;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DentalPMS.Tests;

public sealed class PatientWorkspaceTests(PmsTestHost host) : IClassFixture<PmsTestHost>
{
    [Fact]
    public async Task FrontDesk_CanRegisterSearchEditAndDeactivatePatient()
    {
        using var client = await host.SignInAsAsync("frontdesk");
        var registration = new PatientRequest("  Elise  ", "Duránd", new DateOnly(1988, 4, 14),
            "555-010-5541", "elise@example.test", "Sample Responsible Party", null, "Synthetic Dental", "D-441", null);
        using var created = await PmsTestHost.SendVerifiedAsync(client, HttpMethod.Post, "/api/v1/patients", registration);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var patient = Assert.IsType<PatientResponse>(await created.Content.ReadFromJsonAsync<PatientResponse>());
        Assert.Equal("Elise", patient.FirstName);
        Assert.Equal("D-441", patient.InsuranceMemberReference);

        var search = await client.GetFromJsonAsync<PatientSearchResponse>("/api/v1/patients?search=durand%20elise");
        Assert.Equal(patient.Id, Assert.Single(search!.Items).Id);
        var update = registration with { Phone = "555-010-8877", ExpectedVersion = patient.Version };
        using var updatedResponse = await PmsTestHost.SendVerifiedAsync(client, HttpMethod.Put, $"/api/v1/patients/{patient.Id}", update);
        updatedResponse.EnsureSuccessStatusCode();
        var updated = Assert.IsType<PatientResponse>(await updatedResponse.Content.ReadFromJsonAsync<PatientResponse>());
        Assert.Equal("555-010-8877", updated.Phone);
        Assert.NotEqual(patient.Version, updated.Version);
        using var stale = await PmsTestHost.SendVerifiedAsync(client, HttpMethod.Put, $"/api/v1/patients/{patient.Id}", update);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);

        using var deactivated = await PmsTestHost.SendVerifiedAsync(client, HttpMethod.Post,
            $"/api/v1/patients/{patient.Id}/deactivate", new PatientDeactivateRequest(updated.Version));
        Assert.Equal(HttpStatusCode.NoContent, deactivated.StatusCode);
        var response = await client.GetFromJsonAsync<PatientResponse>($"/api/v1/patients/{patient.Id}");
        Assert.False(Assert.IsType<PatientResponse>(response).Active);
        var excluded = await client.GetFromJsonAsync<PatientSearchResponse>("/api/v1/patients?search=durand");
        Assert.Empty(excluded!.Items);
        var archived = await client.GetFromJsonAsync<PatientSearchResponse>("/api/v1/patients?search=durand&includeInactive=true");
        Assert.Equal(patient.Id, Assert.Single(archived!.Items).Id);

        await using var scope = host.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
        var resource = await database.Patients.Where(item => item.Id == patient.Id).Select(item => item.Resource).SingleAsync();
        Assert.Equal("Patient", resource.Type);
        Assert.False(resource.Active);
    }

    [Fact]
    public async Task MedicalHistory_FiltersByRoleAndKeepsAttributedRevisions()
    {
        using var frontDesk = await host.SignInAsAsync("frontdesk");
        using var provider = await host.SignInAsAsync("provider");
        using var admin = await host.SignInAsAsync("admin");
        var patient = await frontDesk.GetFromJsonAsync<PatientSearchResponse>("/api/v1/patients?search=DEMO-001");
        var history = $"/api/v1/patients/{Assert.Single(patient!.Items).Id}/medical-history";

        using var forbidden = await PmsTestHost.SendVerifiedAsync(frontDesk, HttpMethod.Post, history,
            new { type = "Alert", text = "Unauthorized entry", active = true });
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        using var created = await PmsTestHost.SendVerifiedAsync(frontDesk, HttpMethod.Post, history,
            new { type = "Medication", text = "Synthetic patient-reported item.", active = true });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var original = await created.Content.ReadFromJsonAsync<JsonElement>();
        var originalId = original.GetProperty("id").GetGuid();
        using var amended = await PmsTestHost.SendVerifiedAsync(provider, HttpMethod.Put, $"{history}/{originalId}",
            new { type = "Medication", text = "Synthetic item reviewed and corrected.", active = true, reviewed = true });
        amended.EnsureSuccessStatusCode();

        var receptionView = await frontDesk.GetFromJsonAsync<JsonElement>(history + "?includeHistory=true");
        Assert.Equal(1, receptionView.GetProperty("activeAlertCount").GetInt32());
        Assert.Empty(receptionView.GetProperty("activeAlerts").EnumerateArray());
        Assert.Empty(receptionView.GetProperty("entries").EnumerateArray());
        var adminView = await admin.GetFromJsonAsync<JsonElement>(history);
        var alert = Assert.Single(adminView.GetProperty("entries").EnumerateArray());
        Assert.Equal("Alert", alert.GetProperty("type").GetString());
        var clinicalHistory = await provider.GetFromJsonAsync<JsonElement>(history + "?includeHistory=true");
        Assert.Single(clinicalHistory.GetProperty("activeAlerts").EnumerateArray());
        var entries = clinicalHistory.GetProperty("entries").EnumerateArray().ToArray();
        Assert.Contains(entries, entry => entry.GetProperty("id").GetGuid() == originalId);
        Assert.Contains(entries, entry => entry.GetProperty("supersedesId").ValueKind != JsonValueKind.Null &&
            entry.GetProperty("supersedesId").GetGuid() == originalId && entry.GetProperty("reviewed").GetBoolean());
    }
}
