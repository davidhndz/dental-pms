using System.Text.Json;
using DentalPMS.Api.Features.Billing;
using DentalPMS.Api.Features.Clinical;
using DentalPMS.Api.Features.Presentation.Agent;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Presentation;

internal static class PresentationEndpoints
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static void MapPresentationEndpoints(this RouteGroupBuilder api)
    {
        var clinical = api.MapGroup("").RequireAuthorization("ClinicalRecords").WithTags("Case presentation");
        clinical.MapPost("/patients/{id:guid}/presentations", PrepareAsync);
        clinical.MapPut("/presentations/{id:guid}/text", EditTextAsync);
        clinical.MapPost("/presentations/{id:guid}/present", PresentAsync);

        var desk = api.MapGroup("").RequireAuthorization("ManageAppointments").WithTags("Case presentation");
        desk.MapGet("/patients/{id:guid}/presentations", ListAsync);
        desk.MapGet("/presentations/{id:guid}", GetAsync);
        desk.MapPost("/presentations/{id:guid}/refresh", RefreshAsync);
        desk.MapPost("/presentations/{id:guid}/accept", (Guid id, AcceptRequest request, PresentationAcceptance acceptance,
            HttpContext context, CancellationToken token) => acceptance.AcceptAsync(id, request, context, token));
        desk.MapPost("/presentations/{id:guid}/decline", DeclineAsync);
    }

    private static async Task<IResult> PrepareAsync(Guid id, PrepareRequest request, HttpContext context,
        PmsDbContext database, CaseOptionBuilder builder, PresentationWriter writer, TimeProvider clock,
        CancellationToken token)
    {
        if (await ClinicalAccess.ProviderIdAsync(context, database, token) is null)
            return ApiProblem.Result(context, 403, "An active clinical provider prepares presentations.", "ACCESS_DENIED");

        var patient = await database.Patients.AsNoTracking().Where(item => item.Id == id && item.Active)
            .Select(item => new { item.BirthDate }).SingleOrDefaultAsync(token);
        if (patient is null) return Results.NotFound();

        var actor = ApiProblem.ActorId(context);
        var (items, error) = await builder.BuildAsync(id, request.ScanId, request.TreatmentItemIds ?? [], actor, token);
        if (items is null) return ApiProblem.Invalid(context, error ?? "The presentation could not be prepared.");

        var now = clock.GetUtcNow();
        var facts = Facts(items, AgeBand(patient.BirthDate, now));
        var draft = await writer.WriteAsync(facts, token);
        var presentation = new CasePresentation
        {
            Id = Guid.NewGuid(),
            PatientId = id,
            ScanId = request.ScanId,
            AuthorId = actor,
            Content = Serialize(Merge(items, draft, now))
        };
        presentation.Initialize(actor, now);
        database.CasePresentations.Add(presentation);
        await database.SaveChangesAsync(token);
        return Results.Created($"/api/v1/presentations/{presentation.Id}", await ResponseAsync(presentation, database, token));
    }

    private static async Task<IResult> EditTextAsync(Guid id, EditTextRequest request, HttpContext context,
        PmsDbContext database, TimeProvider clock, CancellationToken token)
    {
        if (await ClinicalAccess.ProviderIdAsync(context, database, token) is null)
            return ApiProblem.Result(context, 403, "An active clinical provider edits presentations.", "ACCESS_DENIED");

        var presentation = await database.CasePresentations.SingleOrDefaultAsync(item => item.Id == id, token);
        if (presentation is null) return Results.NotFound();
        if (presentation.Version != request.Version) return ApiProblem.Stale(context);
        if (presentation.Status != PresentationStatus.Draft)
            return ApiProblem.Result(context, 409, "Only a draft can be edited.", "PRESENTATION_LOCKED");

        var content = Deserialize(presentation.Content);
        var edits = (request.Items ?? []).ToDictionary(item => item.TreatmentItemId);
        if (edits.Count != content.Items.Count || content.Items.Any(item => !edits.ContainsKey(item.TreatmentItemId)) ||
            edits.Values.Any(item => Bad(item.Headline, 90) || Bad(item.Explanation, 700) || Bad(item.WhyNow, 400, true)) ||
            Bad(request.Summary, 600))
            return ApiProblem.Invalid(context, "Enter a headline, an explanation and a summary for every treatment.");

        content = content with
        {
            Items = content.Items.Select(item => item with
            {
                Headline = edits[item.TreatmentItemId].Headline!.Trim(),
                Explanation = edits[item.TreatmentItemId].Explanation!.Trim(),
                WhyNow = edits[item.TreatmentItemId].WhyNow?.Trim() ?? ""
            }).ToList(),
            Summary = request.Summary!.Trim(),
            WrittenBy = content.WrittenBy.EndsWith("+ edited", StringComparison.Ordinal) ? content.WrittenBy : content.WrittenBy + " + edited"
        };
        presentation.Content = Serialize(content);
        presentation.MarkChanged(ApiProblem.ActorId(context), clock.GetUtcNow());
        await database.SaveChangesAsync(token);
        return Results.Ok(await ResponseAsync(presentation, database, token));
    }

    private static async Task<IResult> PresentAsync(Guid id, VersionRequest request, HttpContext context,
        PmsDbContext database, TimeProvider clock, CancellationToken token)
    {
        if (await ClinicalAccess.ProviderIdAsync(context, database, token) is null)
            return ApiProblem.Result(context, 403, "An active clinical provider approves the wording.", "ACCESS_DENIED");

        var presentation = await database.CasePresentations.SingleOrDefaultAsync(item => item.Id == id, token);
        if (presentation is null) return Results.NotFound();
        if (presentation.Version != request.Version) return ApiProblem.Stale(context);
        if (presentation.Status is not (PresentationStatus.Draft or PresentationStatus.Presented))
            return ApiProblem.Result(context, 409, "This presentation is already decided.", "PRESENTATION_LOCKED");

        presentation.Status = PresentationStatus.Presented;
        presentation.MarkChanged(ApiProblem.ActorId(context), clock.GetUtcNow());
        await database.SaveChangesAsync(token);
        return Results.Ok(await ResponseAsync(presentation, database, token));
    }

    private static async Task<IResult> RefreshAsync(Guid id, VersionRequest request, HttpContext context,
        PmsDbContext database, CaseOptionBuilder builder, TimeProvider clock, CancellationToken token)
    {
        var presentation = await database.CasePresentations.SingleOrDefaultAsync(item => item.Id == id, token);
        if (presentation is null) return Results.NotFound();
        if (presentation.Version != request.Version) return ApiProblem.Stale(context);
        if (presentation.Status is not (PresentationStatus.Draft or PresentationStatus.Presented))
            return ApiProblem.Result(context, 409, "This presentation is already decided.", "PRESENTATION_LOCKED");

        var updated = await RebuildAsync(presentation, builder, database, ApiProblem.ActorId(context), clock.GetUtcNow(), token);
        if (updated is null) return ApiProblem.Invalid(context, "These treatments can no longer be presented. Prepare a new presentation.");
        return Results.Ok(await ResponseAsync(presentation, database, token));
    }

    /// <summary>Re-plans the options and keeps the approved wording, unless the wording quoted a figure that changed.</summary>
    internal static async Task<PresentationContent?> RebuildAsync(CasePresentation presentation, CaseOptionBuilder builder,
        PmsDbContext database, Guid actor, DateTimeOffset now, CancellationToken token)
    {
        var content = Deserialize(presentation.Content);
        var (items, _) = await builder.BuildAsync(presentation.PatientId, presentation.ScanId,
            content.Items.Select(item => item.TreatmentItemId).ToList(), actor, token);
        if (items is null) return null;

        var merged = items.Select(item =>
        {
            var old = content.Items.Single(row => row.TreatmentItemId == item.TreatmentItemId);
            return item with { Headline = old.Headline, Explanation = old.Explanation, WhyNow = old.WhyNow };
        }).ToList();
        var updated = content with { Items = merged, BuiltAt = now };
        var draft = new PresentationDraft(merged.Select(item => new DraftItem(item.Key, item.Headline, item.Explanation, item.WhyNow)).ToList(),
            content.Summary, content.Caveats, content.WrittenBy, content.AgentRunId, null);
        var facts = Facts(merged, "adult");
        if (content.WrittenBy != TemplatePresentationWriter.Name && DraftGuard.Problem(draft, facts) is { } problem)
            updated = Merge(merged, TemplatePresentationWriter.Write(facts, $"Options changed, so the wording was reset: {problem}"), now);

        presentation.Content = Serialize(updated);
        presentation.MarkChanged(actor, now);
        await database.SaveChangesAsync(token);
        return updated;
    }

    private static async Task<IResult> DeclineAsync(Guid id, VersionRequest request, HttpContext context,
        PmsDbContext database, TimeProvider clock, CancellationToken token)
    {
        var presentation = await database.CasePresentations.SingleOrDefaultAsync(item => item.Id == id, token);
        if (presentation is null) return Results.NotFound();
        if (presentation.Version != request.Version) return ApiProblem.Stale(context);
        if (presentation.Status is PresentationStatus.Accepted or PresentationStatus.Declined)
            return ApiProblem.Result(context, 409, "This presentation is already decided.", "PRESENTATION_LOCKED");

        var actor = ApiProblem.ActorId(context);
        var now = clock.GetUtcNow();
        presentation.Status = PresentationStatus.Declined;
        presentation.DecidedAt = now;
        presentation.DecidedById = actor;
        presentation.MarkChanged(actor, now);
        await database.SaveChangesAsync(token);
        return Results.Ok(await ResponseAsync(presentation, database, token));
    }

    private static async Task<IResult> ListAsync(Guid id, PmsDbContext database, CancellationToken token)
    {
        var rows = await database.CasePresentations.AsNoTracking().Where(item => item.PatientId == id)
            .OrderByDescending(item => item.CreatedAt).Take(20).ToListAsync(token);
        return Results.Ok(rows.Select(row =>
        {
            var content = Deserialize(row.Content);
            return new
            {
                row.Id,
                status = row.Status.ToString(),
                row.CreatedAt,
                row.DecidedAt,
                treatments = content.Items.Select(item => item.Procedure + (item.ToothNumber is int tooth ? $" (tooth {ToothNotation.Label(tooth)})" : "")).ToList(),
                writtenBy = content.WrittenBy
            };
        }));
    }

    private static async Task<IResult> GetAsync(Guid id, PmsDbContext database, CancellationToken token)
    {
        var presentation = await database.CasePresentations.AsNoTracking().SingleOrDefaultAsync(item => item.Id == id, token);
        return presentation is null ? Results.NotFound() : Results.Ok(await ResponseAsync(presentation, database, token));
    }

    internal static async Task<object> ResponseAsync(CasePresentation presentation, PmsDbContext database, CancellationToken token)
    {
        var content = Deserialize(presentation.Content);
        var run = content.AgentRunId is Guid runId
            ? await database.AgentRuns.AsNoTracking().SingleOrDefaultAsync(item => item.Id == runId, token)
            : null;
        return new
        {
            presentation.Id,
            presentation.PatientId,
            presentation.ScanId,
            status = presentation.Status.ToString(),
            presentation.Version,
            presentation.CreatedAt,
            content,
            choices = presentation.Choices is null ? null : JsonSerializer.Deserialize<List<PresentationChoice>>(presentation.Choices, Json),
            presentation.SignatureName,
            signed = presentation.Signature is not null,
            presentation.DecidedAt,
            agentRun = run is null ? null : new
            {
                run.Model,
                run.Outcome,
                run.Detail,
                run.DurationMs,
                run.InputTokens,
                run.OutputTokens,
                trace = JsonSerializer.Deserialize<List<TraceStep>>(run.Trace, Json)
            }
        };
    }

    internal static WriterFacts Facts(IReadOnlyList<PresentedItem> items, string ageBand) => new(ageBand, items.Select(item =>
        new WriterItem(item.Key, item.ToothNumber, item.Condition, item.Surfaces, item.DoctorNote, item.Procedure, item.Code,
            item.Options.FirstOrDefault(option => option.Estimate is not null)?.Estimate?.Category ?? "Not covered",
            item.Options.Select(option => new WriterOption(option.Kind, option.Title, option.Available, option.ReadyText,
                option.FittingText,
                option.Estimate is { } fee ? PaymentPlans.Currency(fee.Fee) : null,
                option.Estimate is { } paid ? PaymentPlans.Currency(paid.InsurancePays) : null,
                option.Estimate is { } you ? PaymentPlans.Currency(you.PatientPays) : null,
                option.Estimate?.CoveragePercent,
                option.Payments.Where(payment => payment.Months > 0).Select(payment => payment.Label).ToList(),
                option.Note)).ToList())).ToList());

    internal static PresentationContent Merge(IReadOnlyList<PresentedItem> items, PresentationDraft draft, DateTimeOffset now)
    {
        var text = draft.Items.ToDictionary(item => item.Key);
        return new PresentationContent(
            items.Select(item => text.TryGetValue(item.Key, out var written)
                ? item with { Headline = written.Headline, Explanation = written.Explanation, WhyNow = written.WhyNow }
                : item).ToList(),
            draft.Summary, draft.Caveats, draft.WrittenBy, draft.RunId, draft.FallbackReason, now);
    }

    internal static string AgeBand(DateOnly birth, DateTimeOffset now)
    {
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var age = today.Year - birth.Year - (today < birth.AddYears(today.Year - birth.Year) ? 1 : 0);
        return age switch { < 13 => "child", < 18 => "teen", < 65 => "adult", _ => "older adult" };
    }

    internal static string Serialize(PresentationContent content) => JsonSerializer.Serialize(content, Json);

    internal static PresentationContent Deserialize(string json) =>
        JsonSerializer.Deserialize<PresentationContent>(json, Json) ?? throw new InvalidOperationException("Empty presentation.");

    private static bool Bad(string? text, int max, bool optional = false) =>
        string.IsNullOrWhiteSpace(text) ? !optional : text.Trim().Length > max;

    private sealed record PrepareRequest(Guid? ScanId, Guid[]? TreatmentItemIds);
    private sealed record EditTextRequest(Guid Version, ItemText[]? Items, string? Summary);
    private sealed record ItemText(Guid TreatmentItemId, string? Headline, string? Explanation, string? WhyNow);
}

internal sealed record VersionRequest(Guid Version);

internal sealed record AcceptRequest(Guid Version, ChoiceRequest[]? Choices, string? SignatureName, string? Signature);

internal sealed record ChoiceRequest(Guid TreatmentItemId, string? Kind, int Months, int? FittingIndex);
