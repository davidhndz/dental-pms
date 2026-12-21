using System.Text.Json;
using Anthropic;
using Anthropic.Helpers.Beta;
using Anthropic.Models.Beta.Messages;

namespace DentalPMS.Api.Features.Presentation.Agent;

/// <summary>
/// Has Claude write the patient wording with a small tool loop run by the official Anthropic SDK. Every tool is a
/// read-only view of facts the server already computed; the one "write" is submit_draft, which only hands the draft back
/// to us. Nothing the model does changes a record, and the draft is checked by <see cref="DraftGuard"/> before use.
/// </summary>
internal sealed class ClaudePresentationWriter(IConfiguration configuration) : IPresentationModel
{
    public const string DefaultModel = "claude-sonnet-5-5";

    public string Name => $"anthropic:{Model}";

    private string Model => configuration["Agent:Model"] is { Length: > 0 } model ? model : DefaultModel;

    internal const string SystemPrompt =
        """
        You write the patient-facing wording for a dental case presentation shown on a tablet at the chair.
        The dentist has already examined the patient and recorded every finding. You never add, change or question a
        finding, and you never give a diagnosis of your own.

        Read the findings with get_findings, the computed choices with get_options and short background with
        get_procedure_facts, then call submit_draft exactly once with your wording. Do not write anything else after it.

        Writing rules:
        - Plain words a 12-year-old could follow. Short sentences. Warm and calm. Explain any dental word you use.
        - One entry per item key. headline: under 10 words naming the tooth and the problem. explanation: 2 or 3
          sentences on what it is. why_now: 1 or 2 factual sentences on what could happen if it waits, without fear.
        - summary: 2 or 3 sentences comparing the kinds of choices in general terms (printed here, outside lab, waiting).
        - The screen shows prices and times next to your text. Only mention a price, percentage or time if you copy it
          exactly as get_options gives it.
        - Never promise results or insurance payment. No urgency, discounts or sales language. No questions.
        - caveats: at most 3 short sentences written to the patient, such as that insurance amounts are estimates.
          The patient reads them. Never put notes to the dentist or staff there, and never ask anyone to check,
          confirm or verify anything. If something is unclear, write a neutral sentence instead of guessing.
        """;

    public async Task<ModelResult> WriteAsync(WriterFacts facts, CancellationToken token)
    {
        var trace = new List<TraceStep>();
        PresentationDraft? submitted = null;
        string? submitProblem = null;
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);

        BetaRunnableTool Tool(string name, string description, Dictionary<string, JsonElement> properties,
            string[] required, Func<IReadOnlyDictionary<string, JsonElement>, string> run) => new()
            {
                Name = name,
                Definition = new BetaTool
                {
                    Name = name,
                    Description = description,
                    InputSchema = new InputSchema { Properties = properties, Required = required },
                },
                Run = (use, _) =>
                {
                    var output = run(use.Input);
                    trace.Add(new TraceStep(name, Shorten(JsonSerializer.Serialize(use.Input) + " -> " + output)));
                    return Task.FromResult<BetaToolResultBlockParamContent>(output);
                },
            };

        string ItemKeyOrAll(IReadOnlyDictionary<string, JsonElement> input) =>
            input.TryGetValue("key", out var key) && key.ValueKind == JsonValueKind.String ? key.GetString() ?? "" : "";

        var keyProperty = new Dictionary<string, JsonElement>
        {
            ["key"] = JsonSerializer.SerializeToElement(new { type = "string", description = "Item key such as item-1. Omit for all items." })
        };
        var tools = new List<BetaRunnableTool>
        {
            Tool("get_findings", "The doctor's recorded findings, one per item key.", keyProperty, [], input =>
            {
                var key = ItemKeyOrAll(input);
                return JsonSerializer.Serialize(facts.Items.Where(item => key == "" || item.Key == key).Select(item => new
                {
                    item.Key,
                    tooth = item.Tooth,
                    condition = item.Condition ?? "none recorded",
                    surfaces = item.Surfaces,
                    doctor_note = item.DoctorNote,
                    procedure = item.Procedure,
                    procedure_code = item.Code
                }), json);
            }),
            Tool("get_options", "The computed choices for each item: ready times, fee, insurance estimate, payment plans.",
                keyProperty, [], input =>
                {
                    var key = ItemKeyOrAll(input);
                    return JsonSerializer.Serialize(facts.Items.Where(item => key == "" || item.Key == key)
                        .Select(item => new { item.Key, item.Category, item.Options }), json);
                }),
            Tool("get_procedure_facts", "Short, practice-approved background on a procedure code.",
                new Dictionary<string, JsonElement>
                {
                    ["procedure_code"] = JsonSerializer.SerializeToElement(new { type = "string" })
                }, ["procedure_code"], input =>
                    ProcedureFacts.For(input.TryGetValue("procedure_code", out var code) ? code.GetString() ?? "" : "")),
            Tool("get_patient_context", "Who the wording is for. No names or identifiers are available.",
                new Dictionary<string, JsonElement>(), [], _ =>
                    JsonSerializer.Serialize(new { age_band = facts.AgeBand, language = "English" }, json)),
            Tool("submit_draft", "Hand back the finished wording. Call once, at the end.",
                new Dictionary<string, JsonElement>
                {
                    ["items"] = JsonSerializer.SerializeToElement(new
                    {
                        type = "array",
                        items = new
                        {
                            type = "object",
                            properties = new
                            {
                                key = new { type = "string" },
                                headline = new { type = "string" },
                                explanation = new { type = "string" },
                                why_now = new { type = "string" }
                            },
                            required = new[] { "key", "headline", "explanation", "why_now" },
                            additionalProperties = false
                        }
                    }),
                    ["summary"] = JsonSerializer.SerializeToElement(new { type = "string" }),
                    ["caveats"] = JsonSerializer.SerializeToElement(new { type = "array", items = new { type = "string" } })
                }, ["items", "summary", "caveats"], input =>
                {
                    try
                    {
                        var items = input["items"].EnumerateArray().Select(item => new DraftItem(
                            item.GetProperty("key").GetString() ?? "", item.GetProperty("headline").GetString() ?? "",
                            item.GetProperty("explanation").GetString() ?? "", item.GetProperty("why_now").GetString() ?? "")).ToList();
                        var caveats = input["caveats"].EnumerateArray().Select(item => item.GetString() ?? "").ToList();
                        submitted = new PresentationDraft(items, input["summary"].GetString() ?? "", caveats, Name, null, null);
                        return "Saved. You are done.";
                    }
                    catch (Exception error) when (error is KeyNotFoundException or InvalidOperationException)
                    {
                        submitProblem = "The draft did not match the submit_draft schema.";
                        return "The draft did not match the schema. Call submit_draft again with every field.";
                    }
                })
        };

        var key = configuration["ANTHROPIC_API_KEY"] ?? "";
        var timeout = TimeSpan.FromSeconds(Math.Clamp(configuration.GetValue<int?>("Agent:TimeoutSeconds") ?? 45, 5, 120));
        var client = configuration["Agent:BaseUrl"] is { Length: > 0 } baseUrl
            ? new AnthropicClient { ApiKey = key, MaxRetries = 1, Timeout = timeout, BaseUrl = baseUrl }
            : new AnthropicClient { ApiKey = key, MaxRetries = 1, Timeout = timeout };

        var parameters = new MessageCreateParams
        {
            Model = Model,
            MaxTokens = 4000,
            System = SystemPrompt,
            Messages =
            [
                new BetaUserMessageParam
                {
                    Content = $"Write the presentation. The items are {string.Join(", ", facts.Items.Select(item => item.Key))}."
                }
            ],
        };
        if (!Model.Contains("haiku", StringComparison.OrdinalIgnoreCase))
            parameters = parameters with { Betas = ["server-side-fallback-2026-07-01"], Fallbacks = new Default() };

        long input = 0, output = 0;
        string? problem = null;
        var runner = client.Beta.Messages.ToolRunner(parameters, tools, maxIterations: 8);
        await foreach (BetaMessage message in runner.WithCancellation(token))
        {
            input += message.Usage.InputTokens;
            output += message.Usage.OutputTokens;
            var stop = message.StopReason?.Raw();
            trace.Add(new TraceStep("model", $"turn ended: {stop}, {message.Usage.InputTokens} in / {message.Usage.OutputTokens} out"));
            if (stop is "refusal" or "max_tokens") problem = $"The model stopped early ({stop}).";
        }

        problem ??= submitProblem ?? (submitted is null ? "The model did not submit a draft." : null);
        return new ModelResult(problem is null ? submitted : null, input, output, trace, problem);
    }

    private static string Shorten(string text) => text.Length <= 600 ? text : text[..600] + "…";
}

/// <summary>Background the practice approved for each procedure code, so the model never has to recall dental facts.</summary>
internal static class ProcedureFacts
{
    private static readonly Dictionary<string, string> Facts = new(StringComparer.OrdinalIgnoreCase)
    {
        ["D2391"] = "A tooth-coloured filling. The decayed part is removed and the space is filled in one visit.",
        ["D2750"] = "A crown is a cap that covers the whole tooth to protect it after a large filling or a crack.",
        ["D2740"] = "A crown designed on a computer and printed in the office from the scan, usually fitted the same day.",
        ["D9944"] = "A night guard is a thin clear tray worn while sleeping to protect teeth from grinding.",
        ["D9941"] = "A sports guard is a soft tray that protects teeth during contact sports.",
        ["D8680"] = "A retainer is a clear tray that keeps teeth in place after orthodontic treatment.",
        ["IBT"] = "An indirect bonding tray helps place braces brackets accurately.",
        ["D0470"] = "A study model is a printed copy of the teeth used for planning.",
        ["D6190"] = "A surgical guide is a printed tray that guides implant placement.",
        ["D5110"] = "A denture replaces missing teeth and can be taken out.",
        ["D7140"] = "An extraction is removing a tooth that cannot be saved.",
    };

    public static string For(string code)
    {
        var trimmed = code.Trim();
        // Every composite code (one to four surfaces, front or back tooth) shares the filling background.
        if (trimmed.StartsWith("D23", StringComparison.Ordinal)) trimmed = "D2391";
        return Facts.TryGetValue(trimmed, out var fact) ? fact : "No background is on file for this code. Describe it in general terms.";
    }
}
