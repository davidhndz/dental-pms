using DentalPMS.Api.Features.Auth;
using DentalPMS.Api.Features.Manufacturing;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Materials;

internal static class MaterialEndpoints
{
    internal static void MapMaterialEndpoints(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/production").RequireAuthorization("ManageAppointments");
        group.MapGet("/materials", GetAsync);
        group.MapPost("/printers/{id:guid}/refill", RefillAsync);
        group.MapPost("/printers/{id:guid}/replace-vat", ReplaceVatAsync);

        var demo = api.MapGroup("/demo/simulator").RequireAuthorization("ManagePractice");
        demo.MapGet("", (SimulatorControl control) => control.Enabled ? Results.Ok(State(control)) : Results.NotFound());
        demo.MapPut("", (SimulatorSettings request, SimulatorControl control) =>
        {
            if (!control.Enabled) return Results.NotFound();
            if (request.Speed is double speed) control.Speed = speed;
            if (request.Paused is bool paused) control.Paused = paused;
            return Results.Ok(State(control));
        });
        demo.MapPost("/events", async (SimulatorEvent request, SimulatorControl control, PrinterSimulation simulation,
            HttpContext context, CancellationToken token) =>
        {
            if (!control.Enabled) return Results.NotFound();
            var error = await simulation.InjectAsync(request.Kind ?? "", request.PrinterId, token);
            return error is null ? Results.Ok(State(control)) : ApiProblem.Invalid(context, error);
        });
    }

    private static object State(SimulatorControl control) => new { enabled = control.Enabled, speed = control.Speed, paused = control.Paused };

    private static async Task<IResult> GetAsync(PmsDbContext database, TimeProvider clock, CancellationToken token)
    {
        var resins = await database.ResinTypes.AsNoTracking().OrderBy(item => item.Name).ToListAsync(token);
        var names = resins.ToDictionary(item => item.Tag, item => item.Name);
        var lots = await database.ResinLots.AsNoTracking().OrderBy(item => item.ExpiresOn).ThenBy(item => item.LotCode).ToListAsync(token);
        var printers = await database.Printers.AsNoTracking().Where(item => item.RemovedAt == null).OrderBy(item => item.Name).ToListAsync(token);
        var events = await database.PrinterEvents.AsNoTracking().OrderByDescending(item => item.At).Take(40).ToListAsync(token);
        var printerNames = printers.ToDictionary(item => item.Id, item => item.Name);
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        return Results.Ok(new
        {
            today,
            resins,
            lots = lots.Select(lot => new
            {
                lot.Id,
                lot.ResinTag,
                resinName = names.GetValueOrDefault(lot.ResinTag, lot.ResinTag),
                lot.LotCode,
                lot.VolumeMl,
                lot.RemainingMl,
                lot.ExpiresOn,
                daysToExpiry = lot.ExpiresOn.DayNumber - today.DayNumber
            }),
            printers = printers.Select(printer => new
            {
                printer.Id,
                printer.Name,
                printer.Active,
                printer.LoadedResinTag,
                resinName = printer.LoadedResinTag is null ? null : names.GetValueOrDefault(printer.LoadedResinTag, printer.LoadedResinTag),
                printer.TankMl,
                printer.TankCapacityMl,
                printer.TankExpiresOn,
                printer.VatPrintCount,
                printer.VatLifePrints,
                state = printer.TelemetryState,
                printer.LastSeenAt
            }),
            events = events.Select(item => new
            {
                item.Id,
                item.PrinterId,
                printerName = printerNames.GetValueOrDefault(item.PrinterId, "Printer"),
                kind = item.Kind.ToString(),
                severity = item.Severity.ToString(),
                item.Message,
                item.At
            })
        });
    }

    private static async Task<IResult> RefillAsync(Guid id, RefillRequest request, PmsDbContext database,
        TimeProvider clock, HttpContext context, CancellationToken token)
    {
        await using var transaction = await database.BeginSchedulingWriteAsync(token);
        var printer = await database.Printers.SingleOrDefaultAsync(item => item.Id == id && item.RemovedAt == null, token);
        var lot = await database.ResinLots.SingleOrDefaultAsync(item => item.Id == request.LotId, token);
        if (printer is null || lot is null) return Results.NotFound();

        var now = clock.GetUtcNow();
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        if (lot.ExpiresOn < today) return ProductionJobs.Conflict(context, "That bottle has expired. Choose another.");
        if (lot.RemainingMl <= 0) return ProductionJobs.Conflict(context, "That bottle is empty.");
        var running = await database.PrintJobs.AnyAsync(job => job.PrinterId == id && job.ActualSetupAt != null &&
            job.ActualReleaseAt == null, token);
        var swap = printer.LoadedResinTag != lot.ResinTag;
        if (swap && running)
            return ProductionJobs.Conflict(context, "The printer is in use. Change the resin after the current job is cleared.");
        if (swap && printer.TankMl > 0 && !request.Swap)
            return ProductionJobs.Conflict(context, "This bottle is a different resin. Confirm the swap to empty the tank first.");

        if (swap)
        {
            printer.LoadedResinTag = lot.ResinTag;
            printer.TankMl = 0;
        }

        var room = Math.Max(0, printer.TankCapacityMl - printer.TankMl);
        var added = Math.Min(room, request.Ml is decimal asked && asked > 0 ? asked : room);
        added = Math.Min(added, lot.RemainingMl);
        if (added <= 0) return ProductionJobs.Conflict(context, "The tank is already full.");
        printer.TankMl += added;
        printer.TankExpiresOn = lot.ExpiresOn;
        lot.RemainingMl -= added;
        database.PrinterEvents.Add(new PrinterEvent
        {
            Id = Guid.NewGuid(),
            PrinterId = id,
            Kind = PrinterEventKind.TankRefilled,
            Severity = EventSeverity.Info,
            At = now,
            Message = swap ? $"{printer.Name} switched resin and added {added:0} mL from lot {lot.LotCode}."
                : $"{printer.Name} refilled with {added:0} mL from lot {lot.LotCode}."
        });
        await database.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        return Results.Ok(new { printer.Id, printer.TankMl, lot = lot.Id, lotRemainingMl = lot.RemainingMl });
    }

    private static async Task<IResult> ReplaceVatAsync(Guid id, PmsDbContext database, TimeProvider clock, CancellationToken token)
    {
        var printer = await database.Printers.SingleOrDefaultAsync(item => item.Id == id && item.RemovedAt == null, token);
        if (printer is null) return Results.NotFound();
        printer.VatPrintCount = 0;
        database.PrinterEvents.Add(new PrinterEvent
        {
            Id = Guid.NewGuid(),
            PrinterId = id,
            Kind = PrinterEventKind.VatReplaced,
            Severity = EventSeverity.Info,
            At = clock.GetUtcNow(),
            Message = $"Resin vat replaced on {printer.Name}."
        });
        await database.SaveChangesAsync(token);
        return Results.Ok(new { printer.Id, printer.VatPrintCount });
    }
}

internal sealed record RefillRequest(Guid LotId, decimal? Ml, bool Swap);
internal sealed record SimulatorSettings(double? Speed, bool? Paused);
internal sealed record SimulatorEvent(string? Kind, Guid? PrinterId);
