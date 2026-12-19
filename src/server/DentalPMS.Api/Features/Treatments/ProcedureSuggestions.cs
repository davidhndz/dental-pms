using System.Globalization;
using DentalPMS.Api.Features.Clinical;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Treatments;

public sealed record ProcedureSuggestion(Guid CatalogId, string Code, string Name, string? Detail, string Fee, string Reason);

/// <summary>
/// The usual procedures for a condition the doctor flagged, so proposing treatment is one tap instead of a search.
/// These are the customary options only; the doctor chooses, and can always pick anything else from the catalog.
/// </summary>
public static class ProcedureSuggestions
{
    private static readonly string[] Composite = ["D2330", "D2331", "D2332", "D2335", "D2391", "D2392", "D2393", "D2394"];
    private static readonly string[] Crowns = ["D2740", "D2750", "D2790", "D2710"];

    /// <summary>Codes to look for in the catalog, in order, with the reason shown to the doctor.</summary>
    public static IReadOnlyList<(string[] Codes, string Reason)> Rules(ToothCondition condition, int surfaceCount) => condition switch
    {
        ToothCondition.Decay when surfaceCount >= 3 =>
            [(Crowns, "Large decay across several surfaces"), (Composite, "Remove the decay and fill the tooth")],
        ToothCondition.Decay => [(Composite, "Remove the decay and fill the tooth"), (Crowns, "If the decay turns out deep")],
        ToothCondition.ExistingRestoration => [(Composite, "Replace the old filling"), (Crowns, "If too little tooth is left")],
        ToothCondition.Fracture => [(Crowns, "Cover and hold a cracked tooth together"), (Composite, "Repair a small chip")],
        ToothCondition.Crown => [(Crowns, "Replace the crown")],
        ToothCondition.RootCanal => [(Crowns, "Protect a tooth after a root canal")],
        ToothCondition.Missing =>
        [
            (Crowns, "Bridge to fill the gap"), (["D6190"], "Guide for an implant"), (["D5110", "D5120"], "Denture")
        ],
        ToothCondition.Wear => [(["D9944", "D9945"], "Protect worn teeth from grinding")],
        ToothCondition.Watch => [(["D0120"], "Check it again at the next exam")],
        _ => []
    };

    public static void MapProcedureSuggestions(this RouteGroupBuilder api)
    {
        api.MapGet("/patients/{id:guid}/procedure-suggestions", SuggestAsync)
            .RequireAuthorization("ClinicalRecords").WithTags("Treatment plans");
    }

    private static async Task<IResult> SuggestAsync(
        Guid id, ToothCondition? condition, int? tooth, string? surfaces, HttpContext context, PmsDbContext database,
        CancellationToken token)
    {
        var parsed = new List<ToothSurface>();
        foreach (var part in (surfaces ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!Enum.TryParse<ToothSurface>(part, true, out var surface)) return ApiProblem.Invalid(context, "Unknown surface.");
            parsed.Add(surface);
        }

        if (condition is null || (tooth is int number && !ToothNotation.ValidNumber(number)))
        {
            return ApiProblem.Invalid(context, "Choose a condition and a valid tooth.");
        }

        if (!await database.Patients.AnyAsync(patient => patient.Id == id, token))
        {
            return Results.NotFound();
        }

        var catalog = await database.Procedures.AsNoTracking().Where(item => item.Active).ToListAsync(token);
        var fee = await FeeLookup.ForPatientAsync(database, id, token);
        var suggestions = new List<ProcedureSuggestion>();
        foreach (var (codes, reason) in Rules(condition.Value, parsed.Count))
        {
            foreach (var item in catalog.Where(item => codes.Contains(item.Code)).OrderBy(item => Array.IndexOf(codes, item.Code)))
            {
                if (suggestions.Any(existing => existing.CatalogId == item.Id)) continue;
                var code = CdtCodes.Resolve(item.Code, tooth, parsed);
                suggestions.Add(new ProcedureSuggestion(item.Id, code, item.Name, CdtCodes.Detail(code),
                    fee(item).ToString("0.00", CultureInfo.InvariantCulture), reason));
            }
        }

        return Results.Ok(suggestions.Take(4));
    }
}
