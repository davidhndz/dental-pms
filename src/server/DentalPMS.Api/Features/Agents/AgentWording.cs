using System.Text.Json;
using System.Text.RegularExpressions;

namespace DentalPMS.Api.Features.Agents;

/// <summary>An option as the wording step sees it: no names or record ids, only what to say and the one time allowed.</summary>
internal sealed record WordingOption(string Key, string Summary, string? When, string? TemplateReply);

/// <param name="Situation">One or two sentences of plain facts, written with "the patient" instead of a name.</param>
internal sealed record WordingFacts(string Purpose, string Situation, string TemplateReason, IReadOnlyList<WordingOption> Options);

internal sealed record Wording(string Reason, IReadOnlyDictionary<string, string?> Replies, string WrittenBy, Guid? RunId, string? Note);

/// <summary>
/// Words a proposal. The template always works; with a model configured, Claude writes the staff reason and the patient
/// replies, and each reply must pass <see cref="ReplyGuard"/> or the template is used for the whole proposal.
/// </summary>
internal sealed class AgentWording(AgentModelRunner runner)
{
    internal const string System =
        """
        You write for a dental practice. Staff will read your one-line reason before approving a change, and the patient
        may get your text message after staff approve it.

        Call submit_wording exactly once.
        - reason: one sentence under 160 characters for staff, saying what happened and what the plan does.
        - replies: one text per option key that has a template reply. Under 300 characters. Warm, plain and short.
          Start with "Hi {first_name}," and never write a name yourself. If the option has a "when", copy it exactly
          once and mention no other day, date or time. Never mention prices, insurance, links or promises.
          No urgency or sales language. Do not ask more than one question.
        """;

    public async Task<Wording> WriteAsync(WordingFacts facts, CancellationToken token)
    {
        var template = Template(facts);
        var needs = facts.Options.Where(option => option.TemplateReply is not null).ToDictionary(option => option.Key);
        var prompt = new AgentPrompt(facts.Purpose, System,
            JsonSerializer.Serialize(new
            {
                situation = facts.Situation,
                options = facts.Options.Select(option => new
                {
                    key = option.Key,
                    plan = option.Summary,
                    when = option.When,
                    needs_reply = option.TemplateReply is not null
                })
            }, JsonSerializerOptions.Web),
            "submit_wording", "Hand back the staff reason and the patient replies.",
            new
            {
                type = "object",
                properties = new
                {
                    reason = new { type = "string" },
                    replies = new
                    {
                        type = "array",
                        items = new
                        {
                            type = "object",
                            properties = new { key = new { type = "string" }, text = new { type = "string" } },
                            required = new[] { "key", "text" }
                        }
                    }
                },
                required = new[] { "reason", "replies" }
            });

        var ask = await runner.AskAsync(prompt, answer => Problem(answer, needs), token);
        if (ask.Answer is not JsonElement answer) return template with { RunId = ask.RunId, Note = ask.Note };
        var replies = Replies(answer);
        return new Wording(answer.GetProperty("reason").GetString()!.Trim(),
            facts.Options.ToDictionary(option => option.Key, option => option.TemplateReply is null ? null : replies[option.Key]),
            ask.WrittenBy, ask.RunId, null);
    }

    public static Wording Template(WordingFacts facts) =>
        new(facts.TemplateReason, facts.Options.ToDictionary(option => option.Key, option => option.TemplateReply),
            AgentModelRunner.Rules, null, null);

    private static Dictionary<string, string> Replies(JsonElement answer) =>
        answer.GetProperty("replies").EnumerateArray()
            .Select(item => (Key: item.GetProperty("key").GetString() ?? "", Text: (item.GetProperty("text").GetString() ?? "").Trim()))
            .GroupBy(item => item.Key).ToDictionary(group => group.Key, group => group.First().Text);

    private static string? Problem(JsonElement answer, IReadOnlyDictionary<string, WordingOption> needs)
    {
        try
        {
            var reason = answer.GetProperty("reason").GetString() ?? "";
            if (reason.Trim().Length is 0 or > 200) return "The reason was empty or too long.";
            var replies = Replies(answer);
            foreach (var (key, option) in needs)
            {
                if (!replies.TryGetValue(key, out var text)) return $"No reply for {key}.";
                if (ReplyGuard.Problem(text, option.When) is { } problem) return $"{key}: {problem}";
            }

            return null;
        }
        catch (Exception error) when (error is KeyNotFoundException or InvalidOperationException)
        {
            return "The answer did not match the submit_wording schema.";
        }
    }
}

/// <summary>
/// Checks a text before it can go to a patient: short, no prices or links, no pressure, and no day, date or time other
/// than the one the option allows, so a reply can never promise a time the schedule does not hold.
/// </summary>
internal static partial class ReplyGuard
{
    public const int MaxLength = 320;
    public const string NamePlaceholder = "{first_name}";

    private static readonly string[] Banned =
        ["guarantee", "promise", "urgent", "hurry", "act now", "discount", "deal", "last chance", "free of charge", "insurance"];

    public static string? Problem(string text, string? when)
    {
        var trimmed = text.Trim();
        if (trimmed.Length == 0) return "The reply is empty.";
        if (trimmed.Length > MaxLength) return $"The reply is longer than {MaxLength} characters.";
        if (trimmed.Contains('$') || trimmed.Contains("dollar", StringComparison.OrdinalIgnoreCase)) return "The reply mentions money.";
        if (trimmed.Contains("http", StringComparison.OrdinalIgnoreCase) || trimmed.Contains("www.", StringComparison.OrdinalIgnoreCase))
            return "The reply contains a link.";
        if (Banned.FirstOrDefault(word => trimmed.Contains(word, StringComparison.OrdinalIgnoreCase)) is { } banned)
            return $"The reply uses \"{banned}\".";
        if (Braces().Matches(trimmed).Any(match => match.Value != NamePlaceholder)) return "The reply has an unknown placeholder.";
        if (when is not null && !trimmed.Contains(when, StringComparison.Ordinal)) return $"The reply must give the time exactly as \"{when}\".";

        // Every day, date and time mentioned must come from the allowed time.
        var rest = when is null ? trimmed : trimmed.Replace(when, " ", StringComparison.Ordinal);
        if (Times().IsMatch(rest)) return "The reply mentions a time the plan does not hold.";
        if (Days().Match(rest) is { Success: true } day) return $"The reply mentions \"{day.Value}\", which the plan does not hold.";
        return null;
    }

    public static string Personalise(string text, string firstName) => text.Replace(NamePlaceholder, firstName, StringComparison.Ordinal);

    [GeneratedRegex(@"\{[^}]*\}")]
    private static partial Regex Braces();

    [GeneratedRegex(@"\b\d{1,2}(:\d{2})?\s?(am|pm|a\.m\.|p\.m\.)|\b\d{1,2}:\d{2}\b|\bnoon\b|\bmidnight\b", RegexOptions.IgnoreCase)]
    private static partial Regex Times();

    [GeneratedRegex(@"\b(mon|tue|tues|wed|thu|thur|thurs|fri|sat|sun)(day|sday|nesday|rsday|urday)?\b|\b(jan|feb|mar|apr|jun|jul|aug|sep|sept|oct|nov|dec)[a-z]*\.?\s+\d{1,2}\b|\btomorrow\b|\btonight\b|\bnext week\b|\b\d{1,2}/\d{1,2}\b",
        RegexOptions.IgnoreCase)]
    private static partial Regex Days();
}
