using DentalPMS.Api.Features.Practice;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Clinical;

public sealed record ChartFlagsResponse(IReadOnlyList<ToothCondition> Flags, IReadOnlyList<ToothCondition> All, Guid Version);
public sealed record ChartFlagsRequest(ToothCondition[]? Flags, Guid ExpectedVersion);

/// <summary>Which conditions the practice offers as quick flags on a tooth note. Every condition stays valid either way.</summary>
public static class ChartFlagEndpoints
{
    public static readonly ToothCondition[] Defaults =
    [
        ToothCondition.Decay, ToothCondition.Fracture, ToothCondition.Wear, ToothCondition.Watch,
        ToothCondition.ExistingRestoration, ToothCondition.Crown, ToothCondition.RootCanal, ToothCondition.Implant,
        ToothCondition.Sealant, ToothCondition.Missing
    ];

    public static void MapChartFlagEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/chart/flags", GetAsync).RequireAuthorization().WithTags("Dental chart");
        api.MapPut("/practice/chart-flags", SaveAsync).RequireAuthorization("ManagePractice").WithTags("Practice configuration");
    }

    private static async Task<IResult> GetAsync(PmsDbContext database, CancellationToken cancellationToken)
    {
        var practice = await database.Practice.AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        return practice is null ? Results.NotFound() : Results.Ok(ToResponse(practice));
    }

    private static async Task<IResult> SaveAsync(
        ChartFlagsRequest request, HttpContext context, PmsDbContext database, TimeProvider clock,
        CancellationToken cancellationToken)
    {
        var flags = request.Flags ?? [];
        if (flags.Length is < 1 || flags.Any(flag => !Enum.IsDefined(flag)) || flags.Distinct().Count() != flags.Length)
        {
            return ApiProblem.Invalid(context, "Choose at least one condition, each one once.");
        }

        var practice = await database.Practice.SingleOrDefaultAsync(cancellationToken);
        if (practice is null)
        {
            return Results.NotFound();
        }

        if (request.ExpectedVersion != practice.Version)
        {
            return ApiProblem.Stale(context);
        }

        practice.ChartFlags = flags;
        practice.MarkChanged(ApiProblem.ActorId(context), clock.GetUtcNow());
        await database.SaveChangesAsync(cancellationToken);
        return Results.Ok(ToResponse(practice));
    }

    private static ChartFlagsResponse ToResponse(PracticeProfile practice) =>
        new(practice.ChartFlags.Length == 0 ? Defaults : practice.ChartFlags, Enum.GetValues<ToothCondition>(), practice.Version);
}
