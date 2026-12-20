using System.Diagnostics;
using System.Text.Json;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Presentation.Agent;

/// <summary>
/// Picks who writes the wording. With no model configured it is always the template. With a model, each run is capped,
/// timed, traced and checked, and any failure falls back to the template so the chairside screen never waits on it.
/// </summary>
internal sealed class PresentationWriter(
    IPresentationModel model, PmsDbContext database, IConfiguration configuration, TimeProvider clock,
    ILogger<PresentationWriter> logger)
{
    public static string Mode(IConfiguration configuration) =>
        Enabled(configuration)
            ? "anthropic (" + (configuration["Agent:Model"] is { Length: > 0 } name ? name : ClaudePresentationWriter.DefaultModel) + ")"
            : "template";

    internal static bool Enabled(IConfiguration configuration) =>
        string.Equals(configuration["Agent:Provider"], "anthropic", StringComparison.OrdinalIgnoreCase) &&
        !string.IsNullOrWhiteSpace(configuration["ANTHROPIC_API_KEY"]);

    public async Task<PresentationDraft> WriteAsync(WriterFacts facts, CancellationToken token)
    {
        if (!Enabled(configuration)) return TemplatePresentationWriter.Write(facts);

        var now = clock.GetUtcNow();
        var cap = Math.Clamp(configuration.GetValue<int?>("Agent:MaxRunsPerDay") ?? 100, 0, 10000);
        if (await database.AgentRuns.CountAsync(run => run.StartedAt >= now.AddDays(-1), token) >= cap)
            return TemplatePresentationWriter.Write(facts, "The daily limit for model runs was reached.");

        var run = new AgentRun
        {
            Id = Guid.NewGuid(),
            Purpose = "case-presentation",
            Provider = "anthropic",
            Model = model.Name,
            StartedAt = now,
            Outcome = "Running",
            Trace = "[]"
        };
        var watch = Stopwatch.StartNew();
        PresentationDraft result;
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
            limit.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(configuration.GetValue<int?>("Agent:TimeoutSeconds") ?? 45, 5, 120)));
            var answer = await model.WriteAsync(facts, limit.Token);
            run.InputTokens = answer.InputTokens;
            run.OutputTokens = answer.OutputTokens;
            run.Trace = JsonSerializer.Serialize(answer.Trace, JsonSerializerOptions.Web);
            var problem = answer.Problem ?? (answer.Draft is null ? "No draft was returned." : DraftGuard.Problem(answer.Draft, facts));
            if (problem is null)
            {
                run.Outcome = "Used";
                result = answer.Draft! with { WrittenBy = model.Name, RunId = run.Id };
            }
            else
            {
                run.Outcome = "Rejected";
                run.Detail = problem;
                result = TemplatePresentationWriter.Write(facts, $"The model's draft was not used: {problem}") with { RunId = run.Id };
            }
        }
        catch (Exception error) when (error is not OperationCanceledException || !token.IsCancellationRequested)
        {
            // The exception type only: provider messages can echo request content.
            run.Outcome = "Failed";
            run.Detail = error.GetType().Name;
            logger.LogWarning("Presentation model run {RunId} failed with {Error}", run.Id, error.GetType().Name);
            const string reason = "The model could not be reached, so the standard wording is shown.";
            result = TemplatePresentationWriter.Write(facts, reason) with { RunId = run.Id };
        }

        run.DurationMs = (int)Math.Min(int.MaxValue, watch.ElapsedMilliseconds);
        database.AgentRuns.Add(run);
        await database.SaveChangesAsync(token);
        return result;
    }
}
