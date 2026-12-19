using System.Globalization;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Treatments;

internal static class ProcedureCatalogEndpoints
{
    public static void MapProcedureCatalog(this RouteGroupBuilder api)
    {
        var catalog = api.MapGroup("/procedures").RequireAuthorization("ManagePractice").WithTags("Procedure catalog");
        catalog.MapGet("", ListAsync);
        catalog.MapPost("", CreateAsync);
        catalog.MapPut("/{id:guid}", UpdateAsync);
    }

    private static async Task<IResult> ListAsync(PmsDbContext database, CancellationToken cancellationToken)
    {
        var items = await database.Procedures.AsNoTracking().OrderBy(item => item.Code).Take(100)
            .ToListAsync(cancellationToken);
        return Results.Ok(items.Select(ToResponse));
    }

    private static Task<IResult> CreateAsync(
        ProcedureRequest request, HttpContext context, PmsDbContext database, TimeProvider clock, CancellationToken cancellationToken)
    {
        return SaveAsync(null, request, context, database, clock, cancellationToken);
    }

    private static Task<IResult> UpdateAsync(
        Guid id, ProcedureRequest request, HttpContext context,
        PmsDbContext database, TimeProvider clock, CancellationToken cancellationToken)
    {
        return SaveAsync(id, request, context, database, clock, cancellationToken);
    }

    private static async Task<IResult> SaveAsync(
        Guid? id, ProcedureRequest request, HttpContext context,
        PmsDbContext database, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (!FieldValues.Required(request.Code, 20) || !CdtCodes.Valid(request.Code.Trim().ToUpperInvariant()) ||
            !FieldValues.Required(request.Name, 200) ||
            !decimal.TryParse(request.Fee, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var fee) ||
            fee is < 0 or > 9999999999.99m || decimal.Round(fee, 2) != fee ||
            request.DurationMinutes is < 1 or > 1440 || (request.RequiresSurface && !request.RequiresTooth))
        {
            return ApiProblem.Invalid(context, "Enter a CDT code (D and four digits) or a short in-house code, a name, a valid USD fee and duration. Surface selection requires a tooth.");
        }

        var normalizedCode = request.Code.Trim().ToUpperInvariant();
        var item = id is null
            ? new ProcedureCatalogItem { Id = Guid.NewGuid(), Name = request.Name.Trim(), Code = normalizedCode }
            : await database.Procedures.FindAsync([id.Value], cancellationToken);
        if (item is null)
        {
            return Results.NotFound();
        }

        if (id is null)
        {
            item.Initialize(ApiProblem.ActorId(context), clock.GetUtcNow());
            database.Procedures.Add(item);
        }
        else if (item.Version != request.ExpectedVersion)
        {
            return ApiProblem.Stale(context);
        }
        else
        {
            item.MarkChanged(ApiProblem.ActorId(context), clock.GetUtcNow());
        }

        item.Code = normalizedCode;
        item.Name = request.Name.Trim();
        item.Fee = fee;
        item.DurationMinutes = request.DurationMinutes;
        item.RequiresTooth = request.RequiresTooth;
        item.RequiresSurface = request.RequiresSurface;
        item.Active = request.Active;
        await database.SaveChangesAsync(cancellationToken);
        var response = ToResponse(item);
        return id is null ? Results.Created($"/api/v1/procedures/{item.Id}", response) : Results.Ok(response);
    }

    private static ProcedureResponse ToResponse(ProcedureCatalogItem item)
    {
        return new ProcedureResponse(item.Id, item.Code, item.Name, item.Fee.ToString("0.00", CultureInfo.InvariantCulture),
            item.DurationMinutes, item.RequiresTooth, item.RequiresSurface, item.Active, item.Version, CdtCodes.IsCdt(item.Code));
    }

    private sealed record ProcedureRequest(string Code, string Name, string Fee, int DurationMinutes,
        bool RequiresTooth, bool RequiresSurface, bool Active, Guid? ExpectedVersion);
    private sealed record ProcedureResponse(Guid Id, string Code, string Name, string Fee, int DurationMinutes,
        bool RequiresTooth, bool RequiresSurface, bool Active, Guid Version, bool Cdt);
}
