using System.Data;
using System.Globalization;
using DentalPMS.Api.Features.Auth;
using DentalPMS.Api.Features.Billing;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Features.Treatments;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Dashboard;

internal static class DashboardEndpoints
{
    public static void MapDashboard(this RouteGroupBuilder api)
    {
        // The front desk reads today's numbers; billing reads the reports, so either permission opens it.
        var roles = Permissions.Matrix.Where(item => item.Name is Permissions.ManageAppointments or Permissions.ViewReports)
            .SelectMany(item => item.Roles).Distinct().ToArray();
        api.MapGet("/dashboard", ReadAsync).RequireAuthorization(policy => policy.RequireRole(roles)).WithTags("Dashboard");
    }

    private static async Task<IResult> ReadAsync(HttpContext context, PmsDbContext database,
        TimeProvider clock, CancellationToken token, DateOnly? date = null)
    {
        await using var snapshot = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        var timezone = await database.Practice.Select(item => item.Timezone).SingleAsync(token);
        var zone = TimeZoneInfo.FindSystemTimeZoneById(timezone);
        var today = PracticeDay.Date(clock.GetUtcNow(), zone);
        var day = date ?? today;
        if (day.DayNumber < 8 || day >= DateOnly.MaxValue.AddDays(-1))
        {
            return ApiProblem.Invalid(context, "Enter a supported practice date.");
        }

        var start = PracticeDay.Start(day, zone);
        var end = PracticeDay.Start(day.AddDays(1), zone);
        var visits = database.Appointments.AsNoTracking();
        var scheduled = await ReadVisitsAsync(database, visits.Where(item => item.ScheduledStart < end &&
            item.ScheduledEnd > start), token);
        var waiting = day == today
            ? await ReadVisitsAsync(database, visits.Where(item => item.Status == AppointmentStatus.CheckedIn), token)
            : new DashboardVisitList(0, []);
        var treating = day == today
            ? await ReadVisitsAsync(database, visits.Where(item => item.Status == AppointmentStatus.InTreatment), token)
            : new DashboardVisitList(0, []);
        var completed = await ReadVisitsAsync(database, visits.Where(item => item.ActualEnd >= start && item.ActualEnd < end), token);
        var work = TreatmentWorklist.Query(database);
        var unscheduledCount = await work.CountAsync(token);
        var unscheduled = await work.Take(10).ToListAsync(token);
        var financial = Permissions.Matrix.Single(item => item.Name == Permissions.ViewReports).Roles.Any(context.User.IsInRole)
            ? await ReadFinancialsAsync(database, day, end, zone, token) : null;

        await snapshot.CommitAsync(token);
        return Results.Ok(new
        {
            date = day,
            today,
            timezone,
            scheduled,
            waiting,
            inTreatment = treating,
            completed,
            unscheduledCount,
            unscheduled,
            financial
        });
    }

    private static async Task<DashboardVisitList> ReadVisitsAsync(PmsDbContext database, IQueryable<Appointment> visits,
        CancellationToken token)
    {
        var count = await visits.CountAsync(token);
        var rows = await (from visit in visits
                          join patient in database.Patients on visit.PatientId equals patient.Id
                          join provider in database.Providers on visit.ProviderId equals provider.Id
                          join room in database.Operatories on visit.OperatoryId equals room.Id
                          orderby visit.ScheduledStart, visit.Id
                          select new DashboardVisit(visit.Id, patient.Id, patient.FirstName + " " + patient.LastName,
                              provider.DisplayName, room.Name, visit.ScheduledStart, visit.ScheduledEnd,
                              visit.Status, visit.ActualArrival, visit.ActualStart, visit.ActualEnd))
            .Take(30).ToListAsync(token);
        return new DashboardVisitList(count, rows);
    }

    private static async Task<DashboardFinancials> ReadFinancialsAsync(PmsDbContext database, DateOnly day,
        DateTimeOffset end, TimeZoneInfo zone, CancellationToken token)
    {
        var weekStart = day.AddDays(-6);
        var start = PracticeDay.Start(weekStart, zone);
        var performed = await database.CompletedProcedures.AsNoTracking()
            .Where(item => item.CompletedAt >= start && item.CompletedAt < end)
            .Select(item => new { item.CompletedAt, item.Fee }).ToListAsync(token);
        var receipts = await database.LedgerTransactions.AsNoTracking().Where(item => item.TransactionAt >= start &&
                item.TransactionAt < end && (item.Type == LedgerKind.Payment || item.Type == LedgerKind.PaymentReversal))
            .Select(item => new { item.TransactionAt, Amount = item.Type == LedgerKind.Payment ? item.Amount : -item.Amount })
            .ToListAsync(token);

        var balances = database.LedgerTransactions.GroupBy(item => item.PatientId).Select(patient =>
            patient.Sum(item => item.Type == LedgerKind.Payment || item.Type == LedgerKind.CreditAdjustment ? -item.Amount : item.Amount));
        var outstanding = await balances.Where(balance => balance > 0).SumAsync(token);

        var productionByDay = performed.GroupBy(item => PracticeDay.Date(item.CompletedAt, zone))
            .ToDictionary(group => group.Key, group => group.Sum(item => item.Fee));
        var collectionsByDay = receipts.GroupBy(item => PracticeDay.Date(item.TransactionAt, zone))
            .ToDictionary(group => group.Key, group => group.Sum(item => item.Amount));
        var trend = Enumerable.Range(0, 7).Select(weekStart.AddDays).Select(date =>
            new FinancialDay(date, Money(productionByDay.GetValueOrDefault(date)), Money(collectionsByDay.GetValueOrDefault(date))))
            .ToList();

        return new DashboardFinancials(trend[^1].Production, trend[^1].Collections, Money(outstanding), trend);
    }

    private static string Money(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);
}
