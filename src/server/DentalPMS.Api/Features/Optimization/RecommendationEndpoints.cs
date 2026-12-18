using System.Globalization;
using DentalPMS.Api.Features.Manufacturing;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace DentalPMS.Api.Features.Optimization;

internal static class RecommendationEndpoints
{
    private static readonly TimeSpan ProposalLifetime = TimeSpan.FromMinutes(10);

    public static void MapRecommendations(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/production/recommendations").RequireAuthorization("ManageAppointments");
        group.MapPost("", CreateAsync);
        group.MapGet("/{id:guid}", ReviewAsync);
        group.MapPost("/{id:guid}/apply", ApplyAsync);
    }

    private static async Task<IResult> CreateAsync(PlanningSnapshot snapshot, IScheduleOptimizer optimizer, IMemoryCache memory,
        TimeProvider clock, HttpContext context, CancellationToken token)
    {
        var (revision, request) = await snapshot.CaptureAsync(token);
        var result = optimizer.Optimize(request, token);
        var actor = ApiProblem.ActorId(context);
        var proposal = new ProductionProposal(Guid.NewGuid(), revision, clock.GetUtcNow() + ProposalLifetime,
            request.From, request.To, request.Zone.Id, result, MeasureOccupation(request, result, token));
        memory.Set(Key(actor), proposal, ProposalLifetime);
        return Results.Ok(proposal);
    }

    private static async Task<IResult> ReviewAsync(Guid id, IMemoryCache memory, PmsDbContext database,
        TimeProvider clock, HttpContext context, CancellationToken token)
    {
        var proposal = Get(memory, context, id, clock);
        return proposal is not null && proposal.Revision == await SchedulingRevision.ReadAsync(database, token)
            ? Results.Ok(proposal) : Stale(context);
    }

    private static async Task<IResult> ApplyAsync(Guid id, IMemoryCache memory, PmsDbContext database,
        ProductionJobs jobs, TimeProvider clock, HttpContext context, CancellationToken token)
    {
        var proposal = Get(memory, context, id, clock);
        if (proposal is null) return Stale(context);
        if (proposal.Result.Plans.IsEmpty) return ApiProblem.Invalid(context, "The proposal has no feasible assignments.");

        await using var transaction = await database.BeginSchedulingWriteAsync(token);
        if (Get(memory, context, id, clock) is null ||
            proposal.Revision != await SchedulingRevision.ReadAsync(database, token))
            return Stale(context);

        try
        {
            foreach (var item in proposal.Result.Plans)
            {
                var request = new PlanJobRequest(item.Version, Iso(item.Start), item.PrinterId, item.StationId,
                    item.SetupStaffId, item.UnloadStaffId, item.PostProcessStaffId,
                    new JobEstimates(item.SetupMinutes, item.PrintMinutes, item.UnloadMinutes, item.PostProcessMinutes),
                    Iso(item.UnloadStart), Iso(item.PostProcessStart));
                var result = await jobs.ScheduleAsync(item.JobId, request, reschedule: false, context, token);
                if (result is not IStatusCodeHttpResult { StatusCode: 200 }) return Stale(context);
            }

            await transaction.CommitAsync(token);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Stale(context);
        }
        catch (DbUpdateException error) when (ProductionJobs.IsReservationConflict(error))
        {
            return Stale(context);
        }

        // Revision validation also makes replaying a successfully applied proposal stale.
        return Results.Ok(new { scheduledJobs = proposal.Result.Plans.Select(item => item.JobId) });
    }

    private static ProductionProposal? Get(IMemoryCache memory, HttpContext context, Guid id, TimeProvider clock)
    {
        var proposal = memory.Get<ProductionProposal>(Key(ApiProblem.ActorId(context)));
        return proposal?.Id == id && proposal.ExpiresAt > clock.GetUtcNow() ? proposal : null;
    }

    private static string Key(Guid actor) => $"production-proposal:{actor}";

    private static string Iso(DateTimeOffset instant) => instant.ToString("O", CultureInfo.InvariantCulture);

    private static IResult Stale(HttpContext context)
        => ApiProblem.Result(context, 409, "This recommendation changed or expired. Generate a new proposal.", "STALE_PROPOSAL");

    private static IReadOnlyList<PrinterOccupation> MeasureOccupation(
        OptimizationRequest request, OptimizationResult result, CancellationToken token)
    {
        var rows = new List<PrinterOccupation>();
        foreach (var printer in request.Printers.OrderBy(item => item.Name).ThenBy(item => item.Id))
        {
            var existing = request.FixedPrinterBookings.Where(item => item.ResourceId == printer.ResourceId).ToArray();
            var proposed = result.Plans.Where(item => item.PrinterId == printer.Id).ToArray();
            var minute = TimeSpan.FromMinutes(1);
            var start = new DateTimeOffset(
                (request.From.UtcTicks + minute.Ticks - 1) / minute.Ticks * minute.Ticks, TimeSpan.Zero);
            var available = 0;
            var occupied = 0;
            for (var instant = start; instant.AddMinutes(1) <= request.To; instant += minute)
            {
                token.ThrowIfCancellationRequested();
                var end = instant + minute;
                if (!ScheduleTime.Covers(printer.Hours, instant, end, request.Zone)) continue;
                available++;
                if (existing.Any(item => item.Start < end && item.End > instant) ||
                    proposed.Any(item => item.Start < end && item.Release > instant))
                    occupied++;
            }

            rows.Add(new(printer.Name, available, occupied,
                available > 0 ? (double)occupied / available : null));
        }

        return rows;
    }
}

internal sealed record ProductionProposal(Guid Id, long Revision, DateTimeOffset ExpiresAt, DateTimeOffset From,
    DateTimeOffset To, string Timezone, OptimizationResult Result, IReadOnlyList<PrinterOccupation> Printers);

internal sealed record PrinterOccupation(string Name, int AvailableMinutes, int OccupiedMinutes, double? OccupationRatio);
