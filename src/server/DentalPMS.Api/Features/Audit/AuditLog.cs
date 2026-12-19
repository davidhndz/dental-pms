using DentalPMS.Api.Features.Auth;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Audit;

/// <summary>One request by a staff member that read a patient's record or changed anything.</summary>
public sealed class AuditEvent
{
    public long Id { get; init; }
    public DateTimeOffset At { get; init; }
    public Guid StaffId { get; init; }
    /// <summary>"Read" or "Change".</summary>
    public required string Action { get; init; }
    public required string Method { get; init; }
    /// <summary>The route template, such as /api/v1/patients/{id}/ledger, so no free text or query values are kept.</summary>
    public required string Route { get; init; }
    public Guid? PatientId { get; init; }
    public Guid? RecordId { get; init; }
    public int Status { get; init; }
}

internal static class AuditMapping
{
    public static void MapAudit(this ModelBuilder builder)
    {
        builder.Entity<AuditEvent>(entity =>
        {
            entity.ToTable("audit_event");
            entity.Property(item => item.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            entity.Property(item => item.At).HasColumnName("at");
            entity.Property(item => item.StaffId).HasColumnName("staff_id");
            entity.Property(item => item.Action).HasColumnName("action").HasMaxLength(10);
            entity.Property(item => item.Method).HasColumnName("method").HasMaxLength(10);
            entity.Property(item => item.Route).HasColumnName("route").HasMaxLength(200);
            entity.Property(item => item.PatientId).HasColumnName("patient_id");
            entity.Property(item => item.RecordId).HasColumnName("record_id");
            entity.Property(item => item.Status).HasColumnName("status");
            entity.HasIndex(item => new { item.PatientId, item.At });
            entity.HasIndex(item => new { item.StaffId, item.At });
            entity.HasIndex(item => item.At);
        });
    }
}

/// <summary>
/// Records every change, and every read of a patient's record, after the request finishes. Rows are only ever
/// added: there is no endpoint that edits or deletes them.
/// </summary>
internal sealed class AuditMiddleware(RequestDelegate next, ILogger<AuditMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context, IServiceScopeFactory scopes, TimeProvider clock)
    {
        await next(context);

        var staff = context.Features.Get<StaffMember>();
        if (staff is null || context.GetEndpoint() is not RouteEndpoint endpoint) return;
        var route = endpoint.RoutePattern.RawText ?? "";
        // Sign-in plumbing is skipped; turning two-step sign-in on or off is a security change and is logged.
        if (!route.StartsWith("/api/v1/", StringComparison.Ordinal) ||
            (route.StartsWith("/api/v1/auth/", StringComparison.Ordinal) && !route.StartsWith("/api/v1/auth/mfa", StringComparison.Ordinal))) return;

        var method = context.Request.Method;
        var read = HttpMethods.IsGet(method) || HttpMethods.IsHead(method);
        var values = context.Request.RouteValues;
        Guid? patient = null, record = null;
        if (route.StartsWith("/api/v1/patients/{id", StringComparison.Ordinal) && Guid.TryParse(values["id"]?.ToString(), out var routePatient))
            patient = routePatient;
        else if (Guid.TryParse(values["patientId"]?.ToString(), out var named))
            patient = named;
        else if (Guid.TryParse(context.Request.Query["patientId"], out var queried))
            patient = queried;
        if (patient is null && Guid.TryParse(values["id"]?.ToString(), out var routeRecord)) record = routeRecord;

        // Reads are logged only when they open a patient's record; everything that changes data is logged.
        if (read && patient is null) return;

        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
            database.AuditEvents.Add(new AuditEvent
            {
                At = clock.GetUtcNow(),
                StaffId = staff.Id,
                Action = read ? "Read" : "Change",
                Method = method,
                Route = route.Length > 200 ? route[..200] : route,
                PatientId = patient,
                RecordId = record,
                Status = context.Response.StatusCode
            });
            await database.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception error)
        {
            logger.LogError(error, "Unable to write an audit event for {Route}", route);
        }
    }
}

public sealed record AuditRow(long Id, DateTimeOffset At, Guid StaffId, string StaffName, string Action, string Method,
    string Route, string Description, Guid? PatientId, string? PatientName, Guid? RecordId, int Status);
public sealed record AuditPage(IReadOnlyList<AuditRow> Items, bool HasMore);

internal static class AuditEndpoints
{
    public static void MapAuditEndpoints(this RouteGroupBuilder api) =>
        api.MapGet("/audit", SearchAsync).RequireAuthorization(Permissions.ViewAudit).WithTags("Audit");

    private static async Task<IResult> SearchAsync(HttpContext context, PmsDbContext database, CancellationToken token,
        Guid? patientId = null, Guid? staffId = null, string? action = null, string? from = null, string? to = null, int page = 1)
    {
        if (page is < 1 or > 1000 || action is not (null or "" or "Read" or "Change"))
            return ApiProblem.Invalid(context, "Choose a valid action and page.");
        var query = database.AuditEvents.AsNoTracking();
        if (patientId is Guid patient) query = query.Where(item => item.PatientId == patient);
        if (staffId is Guid staff) query = query.Where(item => item.StaffId == staff);
        if (!string.IsNullOrEmpty(action)) query = query.Where(item => item.Action == action);
        if (from is not null && DateTimeOffset.TryParse(from, out var start)) query = query.Where(item => item.At >= start);
        if (to is not null && DateTimeOffset.TryParse(to, out var end)) query = query.Where(item => item.At < end);

        const int size = 50;
        var rows = await (from item in query
                          join member in database.Staff on item.StaffId equals member.Id
                          join person in database.Patients on item.PatientId equals person.Id into people
                          from person in people.DefaultIfEmpty()
                          orderby item.Id descending
                          select new
                          {
                              item,
                              member.Name,
                              PatientName = person == null ? null : person.FirstName + " " + person.LastName
                          }).Skip((page - 1) * size).Take(size + 1).ToListAsync(token);
        return Results.Ok(new AuditPage(rows.Take(size).Select(row => new AuditRow(row.item.Id, row.item.At, row.item.StaffId, row.Name,
            row.item.Action, row.item.Method, row.item.Route, Describe(row.item.Method, row.item.Route), row.item.PatientId,
            row.PatientName, row.item.RecordId, row.item.Status)).ToList(), rows.Count > size));
    }

    /// <summary>A plain description from the route, such as "Viewed ledger" or "Changed findings".</summary>
    internal static string Describe(string method, string route)
    {
        var parts = route.Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Where(part => !part.StartsWith('{') && part is not "api" and not "v1").ToList();
        if (parts.Count > 1 && parts[0] == "patients") parts.RemoveAt(0);
        var subject = parts.Count == 0 ? "patient record" : string.Join(" ", parts).Replace('-', ' ');
        var verb = method switch
        {
            "GET" or "HEAD" => "Viewed",
            "POST" => "Added or acted on",
            "PUT" or "PATCH" => "Changed",
            "DELETE" => "Removed",
            _ => method
        };
        return route == "/api/v1/patients/{id:guid}" && verb == "Viewed" ? "Opened the patient record" : $"{verb} {subject}";
    }
}
