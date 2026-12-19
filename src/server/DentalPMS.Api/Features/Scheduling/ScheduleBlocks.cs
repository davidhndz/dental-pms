using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Scheduling;

public sealed record ScheduleBlockRequest(Guid? ProviderId, Guid? OperatoryId, string Start, string End, string? Reason);
public sealed record ScheduleBlockResponse(Guid Id, Guid? ProviderId, Guid? OperatoryId, DateTimeOffset Start, DateTimeOffset End,
    string Reason);

/// <summary>
/// Blocked time on the calendar (lunch, a meeting, a day off) for one provider or operatory. It is stored as resource
/// unavailability, so booking and Find a time already respect it.
/// </summary>
internal static class ScheduleBlocks
{
    public static void MapScheduleBlocks(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/schedule/blocks").RequireAuthorization("ManageAppointments").WithTags("Scheduling");
        group.MapGet("", ListAsync);
        group.MapPost("", CreateAsync);
        group.MapDelete("/{id:guid}", DeleteAsync);
    }

    private sealed record Owner(Guid ResourceId, Guid? ProviderId, Guid? OperatoryId);

    private static async Task<List<Owner>> OwnersAsync(PmsDbContext database, CancellationToken token)
    {
        var providers = await database.Providers.AsNoTracking().Where(item => item.Active)
            .Select(item => new Owner(item.Staff.ResourceId, item.Id, null)).ToListAsync(token);
        var rooms = await database.Operatories.AsNoTracking().Where(item => item.Active)
            .Select(item => new Owner(item.ResourceId, null, item.Id)).ToListAsync(token);
        return [.. providers, .. rooms];
    }

    private static async Task<IResult> ListAsync(string from, string to, HttpContext context, PmsDbContext database,
        CancellationToken token)
    {
        if (!ScheduleTime.TryInstant(from, out var start) || !ScheduleTime.TryInstant(to, out var end) || end <= start ||
            end - start > TimeSpan.FromDays(62))
            return ApiProblem.Invalid(context, "Enter a range of up to 62 days with UTC offsets.");
        var owners = await OwnersAsync(database, token);
        var ids = owners.Select(item => item.ResourceId).ToArray();
        var rows = await database.ResourceUnavailability.AsNoTracking()
            .Where(item => ids.Contains(item.ResourceId) && item.StartAt < end && item.EndAt > start)
            .OrderBy(item => item.StartAt).ToListAsync(token);
        return Results.Ok(rows.Select(item =>
        {
            var owner = owners.First(candidate => candidate.ResourceId == item.ResourceId);
            return new ScheduleBlockResponse(item.Id, owner.ProviderId, owner.OperatoryId, item.StartAt, item.EndAt, item.Reason);
        }).ToList());
    }

    private static async Task<IResult> CreateAsync(ScheduleBlockRequest request, HttpContext context, PmsDbContext database,
        ResourceRegistry registry, CancellationToken token)
    {
        var reason = request.Reason?.Trim();
        if ((request.ProviderId is null) == (request.OperatoryId is null))
            return ApiProblem.Invalid(context, "Choose one provider or one operatory to block.");
        if (!ScheduleTime.TryInstant(request.Start, out var start) || !ScheduleTime.TryInstant(request.End, out var end) ||
            end <= start || end - start > TimeSpan.FromDays(14) || string.IsNullOrEmpty(reason) || reason.Length > 200)
            return ApiProblem.Invalid(context, "Enter a start before the end (up to 14 days) and a reason of up to 200 characters.");

        var owner = (await OwnersAsync(database, token)).FirstOrDefault(item =>
            (request.ProviderId is not null && item.ProviderId == request.ProviderId) ||
            (request.OperatoryId is not null && item.OperatoryId == request.OperatoryId));
        if (owner is null) return Results.NotFound();

        await using var transaction = await database.BeginSchedulingWriteAsync(token);
        await registry.LockAsync(owner.ResourceId, token);
        if (await database.Reservations.AnyAsync(item => item.ResourceId == owner.ResourceId && item.ReleasedAt == null &&
                item.StartAt < end && item.EndAt > start, token))
            return ApiProblem.Result(context, 409, "There are appointments in that time. Move them before blocking it.", "BLOCK_CONFLICT");
        var block = new ResourceUnavailability
        {
            Id = Guid.NewGuid(),
            ResourceId = owner.ResourceId,
            StartAt = start.ToUniversalTime(),
            EndAt = end.ToUniversalTime(),
            Reason = reason
        };
        database.ResourceUnavailability.Add(block);
        await database.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        return Results.Ok(new ScheduleBlockResponse(block.Id, owner.ProviderId, owner.OperatoryId, block.StartAt, block.EndAt, reason));
    }

    private static async Task<IResult> DeleteAsync(Guid id, PmsDbContext database, CancellationToken token)
    {
        var owners = (await OwnersAsync(database, token)).Select(item => item.ResourceId).ToArray();
        var block = await database.ResourceUnavailability.SingleOrDefaultAsync(item => item.Id == id && owners.Contains(item.ResourceId), token);
        if (block is null) return Results.NotFound();
        database.ResourceUnavailability.Remove(block);
        await database.SaveChangesAsync(token);
        return Results.NoContent();
    }
}
