using System.Net.Http.Json;
using System.Text.Json;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DentalPMS.Tests;

public sealed class ManufacturingMigrationTests(PmsTestHost host) : IClassFixture<PmsTestHost>
{
    [Fact]
    public async Task ExistingVisitAndThreeAppointmentReservationsSurviveManufacturingMigration()
    {
        using var desk = await host.SignInAsAsync("frontdesk");
        var next = DateTime.SpecifyKind(DateTime.UtcNow.Date.AddDays(28), DateTimeKind.Unspecified);
        while (next.DayOfWeek != DayOfWeek.Monday) next = next.AddDays(1);
        var zone = TimeZoneInfo.FindSystemTimeZoneById("America/Los_Angeles");
        using var booked = await PmsTestHost.SendVerifiedAsync(desk, HttpMethod.Post, "/api/v1/appointments", new
        {
            patientId = "da100000-0000-4000-8007-000000000012",
            providerId = "da100000-0000-4000-8004-000000000001",
            operatoryId = "da100000-0000-4000-8006-000000000001",
            appointmentTypeId = "da100000-0000-4000-8009-000000000001",
            scheduledStart = TimeZoneInfo.ConvertTimeToUtc(next.AddHours(10), zone).ToString("O"),
            durationMinutes = 30
        });
        Assert.True(booked.IsSuccessStatusCode, await booked.Content.ReadAsStringAsync());
        var row = await booked.Content.ReadFromJsonAsync<JsonElement>();
        var appointment = row.GetProperty("id").GetGuid();

        await using var scope = host.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
        var before = await ReadReservationIdsAsync(database, appointment);
        Assert.Equal(3, before.Length);

        await database.GetService<IMigrator>().MigrateAsync("20261217204735_AddClinicalNotes");
        var oldRow = await database.Database.SqlQuery<Guid>($"""
            SELECT id AS "Value" FROM appointment WHERE id = {appointment}
            """).SingleAsync();
        Assert.Equal(appointment, oldRow);
        await database.Database.MigrateAsync();

        Assert.Equal(before, await ReadReservationIdsAsync(database, appointment));
        Assert.Empty(await database.Database.GetPendingMigrationsAsync());
    }

    private static Task<Guid[]> ReadReservationIdsAsync(PmsDbContext database, Guid appointment) =>
        database.Reservations.Where(item => item.AppointmentId == appointment && item.PrintJobId == null &&
            item.ProductionTaskId == null && item.ReleasedAt == null).OrderBy(item => item.Id)
            .Select(item => item.Id).ToArrayAsync();
}
