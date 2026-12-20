using System.Text.Json;
using DentalPMS.Api.Features.Auth;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Agents;

public sealed record ProposalResponse(
    Guid Id, ProposalKind Kind, ProposalStatus Status, Guid PatientId, string PatientName, string Title, string Reason,
    string? Quote, IReadOnlyList<ProposalOption> Options, string WrittenBy, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt,
    string? ChosenOption, string? DecidedBy, DateTimeOffset? DecidedAt, string? Outcome, Guid Version);

internal static class ProposalQueries
{
    public static async Task<List<ProposalResponse>> ListAsync(PmsDbContext database, DateTimeOffset now, CancellationToken token,
        ProposalStatus? status = null, Guid? patientId = null, ProposalKind? kind = null, int limit = 50)
    {
        var query = database.AgentProposals.AsNoTracking();
        if (status == ProposalStatus.Open) query = query.Where(item => item.Status == ProposalStatus.Open && item.ExpiresAt > now);
        else if (status is ProposalStatus wanted) query = query.Where(item => item.Status == wanted);
        if (patientId is Guid patient) query = query.Where(item => item.PatientId == patient);
        if (kind is ProposalKind type) query = query.Where(item => item.Kind == type);
        var rows = await (from proposal in query
                          join person in database.Patients on proposal.PatientId equals person.Id
                          join staff in database.Staff on proposal.DecidedById equals staff.Id into deciders
                          from decider in deciders.DefaultIfEmpty()
                          orderby proposal.CreatedAt descending
                          select new { proposal, person.FirstName, person.LastName, Decider = decider == null ? null : decider.Name })
            .Take(Math.Clamp(limit, 1, 200)).ToListAsync(token);
        return rows.Select(row =>
        {
            var item = row.proposal;
            var expired = item.Status == ProposalStatus.Open && item.ExpiresAt <= now;
            return new ProposalResponse(item.Id, item.Kind, expired ? ProposalStatus.Stale : item.Status, item.PatientId,
                $"{row.FirstName} {row.LastName}", item.Title, item.Reason, item.Quote,
                JsonSerializer.Deserialize<List<ProposalOption>>(item.OptionsJson, ProposalExecutor.Json) ?? [],
                item.WrittenBy, item.CreatedAt, item.ExpiresAt, item.ChosenOption, row.Decider, item.DecidedAt,
                expired ? "Expired before anyone applied it." : item.Outcome, item.Version);
        }).ToList();
    }

    public static async Task<ProposalResponse?> FindAsync(PmsDbContext database, Guid id, DateTimeOffset now, CancellationToken token)
    {
        var patient = await database.AgentProposals.Where(item => item.Id == id).Select(item => (Guid?)item.PatientId).SingleOrDefaultAsync(token);
        return patient is null ? null : (await ListAsync(database, now, token, patientId: patient, limit: 200)).SingleOrDefault(item => item.Id == id);
    }
}

internal static class ProposalEndpoints
{
    public static void MapAgentProposals(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/agent").RequireAuthorization(Permissions.ManageAppointments).WithTags("Agents");
        group.MapGet("/proposals", async (PmsDbContext database, TimeProvider clock, CancellationToken token,
                ProposalStatus? status = null, Guid? patientId = null, ProposalKind? kind = null) =>
            Results.Ok(new { proposals = await ProposalQueries.ListAsync(database, clock.GetUtcNow(), token, status, patientId, kind) }));
        group.MapGet("/proposals/summary", async (PmsDbContext database, TimeProvider clock, CancellationToken token) =>
        {
            var now = clock.GetUtcNow();
            var open = await database.AgentProposals.Where(item => item.Status == ProposalStatus.Open && item.ExpiresAt > now)
                .GroupBy(item => item.Kind).Select(group => new { Kind = group.Key, Count = group.Count() }).ToListAsync(token);
            return Results.Ok(new
            {
                open = open.Sum(item => item.Count),
                productionRecovery = open.Where(item => item.Kind == ProposalKind.ProductionRecovery).Sum(item => item.Count),
                scheduleChange = open.Where(item => item.Kind == ProposalKind.ScheduleChange).Sum(item => item.Count)
            });
        });
        group.MapGet("/proposals/{id:guid}", async (Guid id, PmsDbContext database, TimeProvider clock, CancellationToken token) =>
            await ProposalQueries.FindAsync(database, id, clock.GetUtcNow(), token) is { } found ? Results.Ok(found) : Results.NotFound());
        group.MapPost("/proposals/{id:guid}/apply", (Guid id, ApplyProposalRequest request, HttpContext context, ProposalExecutor executor,
            CancellationToken token) => executor.ApplyAsync(id, request, context, token));
        group.MapPost("/proposals/{id:guid}/dismiss", (Guid id, DismissProposalRequest request, HttpContext context,
            ProposalExecutor executor, CancellationToken token) => executor.DismissAsync(id, request, context, token));
        // Runs both agents once now instead of waiting for the background worker: for the demo strip and tests.
        api.MapPost("/agent/run", async (DisruptionAgent disruption, MessageAgent messages, CancellationToken token) =>
                Results.Ok(new { recovery = await disruption.RunAsync(token), schedule = await messages.RunAsync(token) }))
            .RequireAuthorization(Permissions.ManagePractice).WithTags("Agents");
    }
}
