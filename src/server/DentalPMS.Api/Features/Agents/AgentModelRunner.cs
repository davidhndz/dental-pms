using System.Diagnostics;
using System.Text.Json;
using Anthropic;
using Anthropic.Helpers.Beta;
using Anthropic.Models.Beta.Messages;
using DentalPMS.Api.Features.Presentation;
using DentalPMS.Api.Features.Presentation.Agent;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Agents;

/// <summary>
/// One request to a model: a system prompt, the facts as JSON, and one tool it must call with its answer. The model
/// has no other tools, so it can read only what we give it and change nothing.
/// </summary>
internal sealed record AgentPrompt(string Purpose, string System, string Facts, string ToolName, string ToolDescription,
    object InputSchema);

internal sealed record AgentModelAnswer(JsonElement? Submitted, long InputTokens, long OutputTokens, IReadOnlyList<TraceStep> Trace,
    string? Problem);

internal interface IAgentModel
{
    string Name { get; }
    Task<AgentModelAnswer> AskAsync(AgentPrompt prompt, CancellationToken token);
}

/// <summary>The outcome of asking: the checked answer, or null when the rules or template should be used.</summary>
internal sealed record AgentAsk(JsonElement? Answer, string WrittenBy, Guid? RunId, string? Note);

/// <summary>
/// Runs model requests for the agents with the same limits as the presentation writer: off without a key, a daily
/// cap, a timeout, every run traced in agent_run, and any failure or rejected answer falling back to the rules.
/// </summary>
internal sealed class AgentModelRunner(IAgentModel model, PmsDbContext database, IConfiguration configuration, TimeProvider clock,
    ILogger<AgentModelRunner> logger)
{
    public const string Rules = "rules";

    public bool Enabled => PresentationWriter.Enabled(configuration);

    /// <param name="check">Returns a problem with the answer, or null when it can be used.</param>
    public async Task<AgentAsk> AskAsync(AgentPrompt prompt, Func<JsonElement, string?> check, CancellationToken token)
    {
        if (!Enabled) return new(null, Rules, null, null);
        var now = clock.GetUtcNow();
        var cap = Math.Clamp(configuration.GetValue<int?>("Agent:MaxRunsPerDay") ?? 100, 0, 10000);
        if (await database.AgentRuns.CountAsync(run => run.StartedAt >= now.AddDays(-1), token) >= cap)
            return new(null, Rules, null, "The daily limit for model runs was reached.");

        var run = new AgentRun
        {
            Id = Guid.NewGuid(),
            Purpose = prompt.Purpose,
            Provider = "anthropic",
            Model = model.Name,
            StartedAt = now,
            Outcome = "Running",
            Trace = "[]"
        };
        var watch = Stopwatch.StartNew();
        AgentAsk result;
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
            limit.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(configuration.GetValue<int?>("Agent:TimeoutSeconds") ?? 45, 5, 120)));
            var answer = await model.AskAsync(prompt, limit.Token);
            run.InputTokens = answer.InputTokens;
            run.OutputTokens = answer.OutputTokens;
            run.Trace = JsonSerializer.Serialize(answer.Trace, JsonSerializerOptions.Web);
            var problem = answer.Problem ?? (answer.Submitted is not JsonElement submitted ? "No answer was returned." : check(submitted));
            if (problem is null)
            {
                run.Outcome = "Used";
                result = new(answer.Submitted, model.Name, run.Id, null);
            }
            else
            {
                run.Outcome = "Rejected";
                run.Detail = problem.Length > 500 ? problem[..500] : problem;
                result = new(null, Rules, run.Id, $"The model's answer was not used: {problem}");
            }
        }
        catch (Exception error) when (error is not OperationCanceledException || !token.IsCancellationRequested)
        {
            // The exception type only: provider messages can echo request content.
            run.Outcome = "Failed";
            run.Detail = error.GetType().Name;
            logger.LogWarning("Agent model run {RunId} failed with {Error}", run.Id, error.GetType().Name);
            result = new(null, Rules, run.Id, "The model could not be reached, so the rules were used.");
        }

        run.DurationMs = (int)Math.Min(int.MaxValue, watch.ElapsedMilliseconds);
        database.AgentRuns.Add(run);
        await database.SaveChangesAsync(token);
        return result;
    }
}

/// <summary>Asks Claude through the official SDK with a single submit tool.</summary>
internal sealed class ClaudeAgentModel(IConfiguration configuration) : IAgentModel
{
    public string Name => $"anthropic:{Model}";

    /// <summary>Reading texts and wording short replies are simple jobs, so they use the fast, low-cost model;
    /// presentations keep their own setting (Agent:Model).</summary>
    public const string DefaultModel = "claude-haiku-5-5";

    private string Model => configuration["Agents:Model"] is { Length: > 0 } model ? model : DefaultModel;

    public async Task<AgentModelAnswer> AskAsync(AgentPrompt prompt, CancellationToken token)
    {
        var trace = new List<TraceStep>();
        JsonElement? submitted = null;
        var schema = JsonSerializer.SerializeToElement(prompt.InputSchema);
        var properties = schema.GetProperty("properties").EnumerateObject().ToDictionary(item => item.Name, item => item.Value.Clone());
        var required = schema.TryGetProperty("required", out var names) ? names.EnumerateArray().Select(item => item.GetString() ?? "").ToArray() : [];
        var tools = new List<BetaRunnableTool>
        {
            new()
            {
                Name = prompt.ToolName,
                Definition = new BetaTool
                {
                    Name = prompt.ToolName,
                    Description = prompt.ToolDescription,
                    InputSchema = new InputSchema { Properties = properties, Required = required },
                },
                Run = (use, _) =>
                {
                    submitted = JsonSerializer.SerializeToElement(use.Input);
                    var text = JsonSerializer.Serialize(use.Input);
                    trace.Add(new TraceStep(prompt.ToolName, text.Length <= 600 ? text : text[..600] + "…"));
                    return Task.FromResult<BetaToolResultBlockParamContent>("Saved. You are done.");
                },
            }
        };

        var key = configuration["ANTHROPIC_API_KEY"] ?? "";
        var timeout = TimeSpan.FromSeconds(Math.Clamp(configuration.GetValue<int?>("Agent:TimeoutSeconds") ?? 45, 5, 120));
        var client = configuration["Agent:BaseUrl"] is { Length: > 0 } baseUrl
            ? new AnthropicClient { ApiKey = key, MaxRetries = 1, Timeout = timeout, BaseUrl = baseUrl }
            : new AnthropicClient { ApiKey = key, MaxRetries = 1, Timeout = timeout };
        var parameters = new MessageCreateParams
        {
            Model = Model,
            MaxTokens = 1500,
            System = prompt.System,
            Messages = [new BetaUserMessageParam { Content = prompt.Facts }],
        };
        if (!Model.Contains("haiku", StringComparison.OrdinalIgnoreCase))
            parameters = parameters with { Betas = ["server-side-fallback-2026-07-01"], Fallbacks = new Default() };

        long input = 0, output = 0;
        string? problem = null;
        var runner = client.Beta.Messages.ToolRunner(parameters, tools, maxIterations: 3);
        await foreach (BetaMessage message in runner.WithCancellation(token))
        {
            input += message.Usage.InputTokens;
            output += message.Usage.OutputTokens;
            var stop = message.StopReason?.Raw();
            trace.Add(new TraceStep("model", $"turn ended: {stop}, {message.Usage.InputTokens} in / {message.Usage.OutputTokens} out"));
            if (stop is "refusal" or "max_tokens") problem = $"The model stopped early ({stop}).";
            if (submitted is not null) break;
        }

        problem ??= submitted is null ? $"The model did not call {prompt.ToolName}." : null;
        return new AgentModelAnswer(problem is null ? submitted : null, input, output, trace, problem);
    }
}
