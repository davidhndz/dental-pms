using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace DentalPMS.Tests;

public sealed class VisitNoteTests(PmsTestHost host) : IClassFixture<PmsTestHost>
{
    [Fact]
    public async Task SigningBindsReviewedVersion_PreservesNote_AndAllowsAttributedAddenda()
    {
        using var desk = await host.SignInAsAsync("frontdesk");
        using var admin = await host.SignInAsAsync("admin");
        using var provider = await host.SignInAsAsync("provider");
        using var secondProvider = await host.SignInAsAsync("provider");
        using var reviewer = await host.SignInAsAsync("provider2");

        var patientId = Id(7, 6);
        var appointment = await StartVisitAsync(desk, provider, patientId);
        var appointmentId = IdOf(appointment);
        var create = new { appointmentId, content = new { subjective = "Synthetic draft", objective = "", assessment = "", plan = "" } };
        var draft = await PostAsync(provider, "/api/v1/clinical-notes", create);
        var noteId = IdOf(draft);
        var notePath = $"/api/v1/clinical-notes/{noteId}";
        var version = draft.GetProperty("version").GetGuid();
        using var blockedDesk = await SendAsync(desk, HttpMethod.Post, notePath + "/sign", new { expectedVersion = version });
        using var blockedAdmin = await SendAsync(admin, HttpMethod.Post, notePath + "/sign", new { expectedVersion = version });
        using var blockedReviewer = await SendAsync(reviewer, HttpMethod.Post, notePath + "/sign", new { expectedVersion = version });
        Assert.Equal(HttpStatusCode.Forbidden, blockedDesk.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, blockedAdmin.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, blockedReviewer.StatusCode);

        var patientNotes = $"/api/v1/patients/{patientId}/clinical-notes";
        var reviewerDraftView = await reviewer.GetFromJsonAsync<JsonElement>(patientNotes);
        Assert.Empty(reviewerDraftView.GetProperty("items").EnumerateArray());

        var content = new { subjective = "Synthetic reviewed version", objective = "Exam documented", assessment = "Review", plan = "Follow up" };
        using var updated = await SendAsync(provider, HttpMethod.Put, notePath, new { content, expectedVersion = version });
        updated.EnsureSuccessStatusCode();
        var current = await updated.Content.ReadFromJsonAsync<JsonElement>();
        using var stale = await SendAsync(provider, HttpMethod.Post, notePath + "/sign", new { expectedVersion = version });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);

        var signature = new { expectedVersion = current.GetProperty("version").GetGuid() };
        var signatures = await Task.WhenAll(SendAsync(provider, HttpMethod.Post, notePath + "/sign", signature),
            SendAsync(secondProvider, HttpMethod.Post, notePath + "/sign", signature));
        using var winner = Assert.Single(signatures, response => response.StatusCode == HttpStatusCode.OK);
        using var conflict = Assert.Single(signatures, response => response.StatusCode == HttpStatusCode.Conflict);
        var signed = await winner.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Synthetic reviewed version", signed.GetProperty("content").GetProperty("subjective").GetString());
        Assert.False(signed.GetProperty("canEdit").GetBoolean());
        using var lateEdit = await SendAsync(provider, HttpMethod.Put, notePath,
            new { content = create.content, expectedVersion = signed.GetProperty("version").GetGuid() });
        Assert.Equal(HttpStatusCode.Conflict, lateEdit.StatusCode);
        using var deniedRead = await desk.GetAsync(patientNotes);
        Assert.Equal(HttpStatusCode.Forbidden, deniedRead.StatusCode);

        var correction = new { requestId = Guid.NewGuid(), content = "Synthetic addendum" };
        await PostAsync(reviewer, notePath + "/addenda", correction);
        var amended = await PostAsync(reviewer, notePath + "/addenda", correction);
        var addendum = Assert.Single(amended.GetProperty("addenda").EnumerateArray());
        Assert.Equal("Clinical Provider Two", addendum.GetProperty("authorName").GetString());
        Assert.Equal("Synthetic reviewed version", amended.GetProperty("content").GetProperty("subjective").GetString());

        await using var scope = host.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
        var same = await database.Database.ExecuteSqlInterpolatedAsync($"UPDATE clinical_note SET subjective = subjective WHERE id = {noteId}");
        Assert.Equal(1, same);
        var change = await Assert.ThrowsAsync<PostgresException>(() => database.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE clinical_note SET subjective = 'overwritten' WHERE id = {noteId}"));
        Assert.Equal(PostgresErrorCodes.CheckViolation, change.SqlState);
        var deleted = await Assert.ThrowsAsync<PostgresException>(() => database.Database.ExecuteSqlInterpolatedAsync(
            $"DELETE FROM clinical_note WHERE id = {noteId}"));
        Assert.Equal(PostgresErrorCodes.CheckViolation, deleted.SqlState);
        var editedAddendum = await Assert.ThrowsAsync<PostgresException>(() => database.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE clinical_note_addendum SET content = 'overwritten' WHERE id = {correction.requestId}"));
        Assert.Equal(PostgresErrorCodes.CheckViolation, editedAddendum.SqlState);
    }

    private static async Task<JsonElement> StartVisitAsync(HttpClient desk, HttpClient provider, Guid patient)
    {
        var timezone = TimeZoneInfo.FindSystemTimeZoneById("America/Los_Angeles");
        var today = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, timezone).Date;
        var nextMonday = today.AddDays(8 - (int)today.DayOfWeek).AddHours(10);
        var scheduledStart = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(nextMonday, DateTimeKind.Unspecified), timezone).ToString("O");
        var booked = await PostAsync(desk, "/api/v1/appointments", new
        {
            patientId = patient,
            providerId = Id(4, 1),
            operatoryId = Id(6, 1),
            appointmentTypeId = Id(9, 1),
            scheduledStart
        });
        var path = $"/api/v1/appointments/{IdOf(booked)}";
        var checkedIn = await PostAsync(desk, path + "/check-in", new { expectedVersion = booked.GetProperty("version").GetGuid() });
        return await PostAsync(provider, path + "/start", new { expectedVersion = checkedIn.GetProperty("version").GetGuid() });
    }

    private static Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string path, object request) =>
        PmsTestHost.SendVerifiedAsync(client, method, path, request);

    private static async Task<JsonElement> PostAsync(HttpClient client, string path, object request)
    {
        using var response = await SendAsync(client, HttpMethod.Post, path, request);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static Guid IdOf(JsonElement item) => item.GetProperty("id").GetGuid();
    private static Guid Id(int group, int number) => Guid.Parse($"da100000-0000-4000-8{group:x3}-{number:D12}");
}
