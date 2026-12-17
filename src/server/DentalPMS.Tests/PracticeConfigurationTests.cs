using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using DentalPMS.Api.Features.Auth;
using DentalPMS.Api.Features.Practice;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DentalPMS.Tests;

public sealed class PracticeConfigurationTests(PmsTestHost host) : IClassFixture<PmsTestHost>
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task PracticeHours_RejectFrontDeskAndOverlaps_AndPersistAdminChanges()
    {
        using var admin = await host.SignInAsAsync("admin");
        using var frontDesk = await host.SignInAsAsync("frontdesk");
        var practice = Assert.IsType<PracticeResponse>(await admin.GetFromJsonAsync<PracticeResponse>("/api/v1/practice", JsonOptions));
        var hours = new[]
        {
            new WeeklyHours(DayOfWeek.Monday, new TimeOnly(8, 0), new TimeOnly(12, 0)),
            new WeeklyHours(DayOfWeek.Monday, new TimeOnly(12, 0), new TimeOnly(17, 0))
        };
        var request = new PracticeRequest("Example Dental", "America/Los_Angeles", null, null, practice.Version, hours);
        using var unauthorized = await PmsTestHost.SendVerifiedAsync(frontDesk, HttpMethod.Put, "/api/v1/practice", request);
        Assert.Equal(HttpStatusCode.Forbidden, unauthorized.StatusCode);

        var overlap = request with { Hours = [hours[0], new WeeklyHours(DayOfWeek.Monday, new TimeOnly(11, 30), hours[1].LocalEnd)] };
        using var invalid = await PmsTestHost.SendVerifiedAsync(admin, HttpMethod.Put, "/api/v1/practice", overlap);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        using var saved = await PmsTestHost.SendVerifiedAsync(admin, HttpMethod.Put, "/api/v1/practice", request);
        saved.EnsureSuccessStatusCode();
        var next = Assert.IsType<PracticeResponse>(await admin.GetFromJsonAsync<PracticeResponse>("/api/v1/practice", JsonOptions));
        Assert.Equal("Example Dental", next.Name);
        Assert.Equal(hours.Length, next.Hours.Count);
        using var stale = await PmsTestHost.SendVerifiedAsync(admin, HttpMethod.Put, "/api/v1/practice", request);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
    }

    [Fact]
    public async Task ProviderAvailability_UsesExistingStaffResource_AndNormalizesOffsets()
    {
        using var admin = await host.SignInAsAsync("admin");
        var provider = (await admin.GetFromJsonAsync<ProviderResponse[]>("/api/v1/providers"))!.First();
        var path = $"/api/v1/resources/{provider.ResourceId}/availability";
        var schedule = Assert.IsType<AvailabilityResponse>(await admin.GetFromJsonAsync<AvailabilityResponse>(path, JsonOptions));
        var updated = new AvailabilityRequest(schedule.Version, schedule.Hours.ToArray(),
            [new UnavailablePeriod("2026-12-29T09:00:00-08:00", "2026-12-29T11:00:00-08:00", "Synthetic exception")]);
        using var response = await PmsTestHost.SendVerifiedAsync(admin, HttpMethod.Put, path, updated);
        response.EnsureSuccessStatusCode();

        var result = Assert.IsType<AvailabilityResponse>(await admin.GetFromJsonAsync<AvailabilityResponse>(path, JsonOptions));
        var exception = Assert.Single(result.Exceptions);
        Assert.StartsWith("2026-12-29T17:00:00", exception.StartAt, StringComparison.Ordinal);
        Assert.NotEqual(schedule.Version, result.Version);
        using var stale = await PmsTestHost.SendVerifiedAsync(admin, HttpMethod.Put, path, updated);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
    }

    [Fact]
    public async Task ProviderDesignation_ReusesClinicalStaffResourceAndPreservesInactiveRecord()
    {
        using var admin = await host.SignInAsAsync("admin");
        const string username = "clinical-add-test";
        var request = new StaffRequest("Synthetic Clinician", username, StaffRoles.ClinicalProvider,
            true, null, PmsTestHost.Password);
        using var account = await PmsTestHost.SendVerifiedAsync(admin, HttpMethod.Post, "/api/v1/staff", request);
        Assert.Equal(HttpStatusCode.Created, account.StatusCode);
        var staff = Assert.IsType<StaffResponse>(await account.Content.ReadFromJsonAsync<StaffResponse>());
        var designation = new ProviderRequest(staff.Id, "Dr. Synthetic Test", true, null);
        using var providerResponse = await PmsTestHost.SendVerifiedAsync(admin, HttpMethod.Post, "/api/v1/providers", designation);
        Assert.Equal(HttpStatusCode.Created, providerResponse.StatusCode);
        var provider = Assert.IsType<ProviderResponse>(await providerResponse.Content.ReadFromJsonAsync<ProviderResponse>());

        await using var scope = host.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
        var resourceId = await database.Staff.Where(item => item.Id == staff.Id).Select(item => item.ResourceId).SingleAsync();
        Assert.Equal(resourceId, provider.ResourceId);

        using var inactive = await PmsTestHost.SendVerifiedAsync(admin, HttpMethod.Put, $"/api/v1/providers/{provider.Id}",
            designation with { Active = false, ExpectedVersion = provider.Version });
        inactive.EnsureSuccessStatusCode();
        var activeList = await admin.GetFromJsonAsync<ProviderResponse[]>("/api/v1/providers");
        Assert.DoesNotContain(activeList!, item => item.Id == provider.Id);
        var completeList = await admin.GetFromJsonAsync<ProviderResponse[]>("/api/v1/providers?includeInactive=true");
        Assert.Contains(completeList!, item => item.Id == provider.Id && !item.Active);
    }
}
