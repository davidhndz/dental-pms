using System.Text.Json;
using System.Text.RegularExpressions;

namespace DentalPMS.Api.Features.Agents;

public enum IntentKind
{
    Reschedule,
    Cancel,
    RunningLate,
    Confirm,
    Question,
    Other
}

/// <summary>What a patient's text asks for, in fixed values only, so a planner can act on it without reading prose.</summary>
public sealed record MessageIntent(
    IntentKind Kind, IReadOnlySet<DayOfWeek> Days, string TimeOfDay, int? AfterHour, int? BeforeHour, bool Tomorrow, int WeekOffset,
    int? MinutesLate, bool Confident)
{
    public static readonly string[] TimesOfDay = ["any", "morning", "afternoon", "evening"];

    public static MessageIntent None(IntentKind kind, bool confident = true) =>
        new(kind, new HashSet<DayOfWeek>(), "any", null, null, false, 0, null, confident);

    /// <summary>The preference in words for staff, such as "Thursday afternoon" or "next week after 3 PM".</summary>
    public string Describe()
    {
        var parts = new List<string>();
        if (Tomorrow) parts.Add("tomorrow");
        if (WeekOffset > 0) parts.Add("next week");
        if (Days.Count > 0)
            parts.Add(string.Join(" or ", Days.OrderBy(day => ((int)day + 6) % 7).Select(day => day.ToString())));
        if (TimeOfDay != "any") parts.Add(TimeOfDay);
        if (AfterHour is int after) parts.Add($"after {Hour(after)}");
        if (BeforeHour is int before) parts.Add($"before {Hour(before)}");
        return parts.Count == 0 ? "another time" : string.Join(" ", parts);
    }

    private static string Hour(int hour) => hour switch { 0 => "12 AM", 12 => "12 PM", < 12 => $"{hour} AM", _ => $"{hour - 12} PM" };
}

/// <summary>
/// Reads a patient's text with keywords and patterns. It stands in for the model when no key is set, and is the fallback
/// when the model's answer is unusable. It marks itself unsure rather than guessing.
/// </summary>
public static partial class RuleIntentParser
{
    private static readonly (string Word, DayOfWeek Day)[] DayWords =
    [
        ("monday", DayOfWeek.Monday), ("mon", DayOfWeek.Monday), ("tuesday", DayOfWeek.Tuesday), ("tues", DayOfWeek.Tuesday),
        ("tue", DayOfWeek.Tuesday), ("wednesday", DayOfWeek.Wednesday), ("wed", DayOfWeek.Wednesday), ("thursday", DayOfWeek.Thursday),
        ("thurs", DayOfWeek.Thursday), ("thur", DayOfWeek.Thursday), ("thu", DayOfWeek.Thursday), ("friday", DayOfWeek.Friday),
        ("fri", DayOfWeek.Friday), ("saturday", DayOfWeek.Saturday), ("sat", DayOfWeek.Saturday), ("sunday", DayOfWeek.Sunday),
        ("sun", DayOfWeek.Sunday)
    ];

    private static readonly string[] CancelWords =
        ["cancel", "can't make it", "cant make it", "cannot make it", "won't make it", "wont make it", "can't come", "cant come",
            "not able to come", "unable to come", "not coming", "need to skip", "able to make it", "make it until", "make it before"];

    private static readonly string[] MoveWords =
        ["reschedule", "re-schedule", "move", "change", "instead", "different time", "different day", "another time", "another day",
            "push", "switch", "later time", "earlier time", "come in on", "come in at", "come on", "can i come", "could i come",
            "any openings", "any spots", "rebook", "available", "availability", "any space", "a space", "an opening", "a spot",
            "a slot", "any slots", "later in the day", "later that day", "fit me in"];

    private static readonly string[] VisitWords =
        ["appointment", "appt", "visit", "cleaning", "checkup", "check-up", "fitting", "crown", "time", "day", "reschedule", "rebook"];

    private static readonly string[] LateWords =
        ["running late", "run late", "be late", "bit late", "little late", "few minutes late", "mins late", "minutes late", "min late",
            "running behind", "stuck in traffic", "in traffic", "on my way", "be there in", "be a few"];

    private static readonly string[] ConfirmWords =
        ["see you then", "see you there", "sounds good", "that works", "confirmed", "i'll be there", "ill be there", "will be there"];

    public static MessageIntent Parse(string text)
    {
        var lower = " " + Spaces().Replace(text.ToLowerInvariant().Replace('’', '\''), " ").Trim() + " ";
        bool Has(IEnumerable<string> words) => words.Any(word => lower.Contains(word, StringComparison.Ordinal));

        var days = DayWords.Where(item => Regex.IsMatch(lower, $@"\b{item.Word}\b")).Select(item => item.Day).ToHashSet();
        if (Regex.IsMatch(lower, @"\bweekdays?\b")) days = [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday];
        var tomorrow = lower.Contains("tomorrow", StringComparison.Ordinal);
        var nextWeek = lower.Contains("next week", StringComparison.Ordinal);
        var time = lower.Contains("morning", StringComparison.Ordinal) || Regex.IsMatch(lower, @"\bin the am\b") ? "morning"
            : lower.Contains("afternoon", StringComparison.Ordinal) || lower.Contains("after lunch", StringComparison.Ordinal) ? "afternoon"
            : lower.Contains("evening", StringComparison.Ordinal) || lower.Contains("after work", StringComparison.Ordinal) ? "evening"
            : "any";
        int? after = After().Match(lower) is { Success: true } a ? ToHour(a) : null;
        if (after is < 0 or > 23) after = null;
        int? before = Before().Match(lower) is { Success: true } b ? ToHour(b) : null;
        if (before is < 0 or > 23) before = null;
        // "can't make it until 3" means after 3; "I'm free until 3" means before 3.
        if (Until().Match(lower) is { Success: true } u)
        {
            var negative = Regex.IsMatch(lower, @"\b(not|can't|cant|cannot|won't|wont|unable|no way)\b");
            if (negative) after ??= ToHour(u);
            else before ??= ToHour(u);
            if (after is < 0 or > 23) after = null;
            if (before is < 0 or > 23) before = null;
        }

        // "at 9am" with no other bound means a morning visit.
        if (time == "any" && after is null && before is null && Regex.IsMatch(lower, @"\d\s?(am|a\.m\.)(\W|$)")) time = "morning";
        var hasWhen = days.Count > 0 || tomorrow || nextWeek || time != "any" || after is not null || before is not null;

        if (Has(LateWords) || Regex.IsMatch(lower, @"\blate\b") && !hasWhen)
        {
            int? minutes = Minutes().Match(lower) is { Success: true } m ? int.Parse(m.Groups[1].Value) :
                lower.Contains("half an hour", StringComparison.Ordinal) || lower.Contains("half hour", StringComparison.Ordinal) ? 30 :
                lower.Contains("an hour", StringComparison.Ordinal) ? 60 : null;
            return MessageIntent.None(IntentKind.RunningLate) with { MinutesLate = minutes is > 0 and <= 240 ? minutes : null };
        }

        var moving = Has(MoveWords);
        if (Has(CancelWords) && !moving && !hasWhen) return MessageIntent.None(IntentKind.Cancel);
        if (moving || hasWhen && (lower.Contains('?') || Has(CancelWords)))
        {
            // A day or time on its own ("Thursday?") is a fair guess. A verb alone ("can we change it") only counts when it is
            // about the visit, so "change my address" is not read as a reschedule.
            return new MessageIntent(IntentKind.Reschedule, days, time, after, before, tomorrow, nextWeek ? 1 : 0, null,
                Confident: hasWhen || moving && Has(VisitWords));
        }

        if (Has(ConfirmWords)) return MessageIntent.None(IntentKind.Confirm);
        return MessageIntent.None(lower.Contains('?') ? IntentKind.Question : IntentKind.Other);
    }

    /// <summary>"after 3" means 3 PM: dental hours run from about 7 AM to 7 PM.</summary>
    private static int ToHour(Match match)
    {
        var hour = int.Parse(match.Groups[1].Value);
        var suffix = match.Groups[2].Value;
        if (suffix.StartsWith('p') && hour < 12) return hour + 12;
        if (suffix.StartsWith('a')) return hour % 12;
        return hour is >= 1 and <= 6 ? hour + 12 : hour;
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"\bafter (\d{1,2})(?::\d{2})?\s?(am|pm|a\.m\.|p\.m\.)?")]
    private static partial Regex After();

    [GeneratedRegex(@"\b(?:until|till|til|'til) (\d{1,2})(?::\d{2})?\s?(am|pm|a\.m\.|p\.m\.)?")]
    private static partial Regex Until();

    [GeneratedRegex(@"\bbefore (\d{1,2})(?::\d{2})?\s?(am|pm|a\.m\.|p\.m\.)?")]
    private static partial Regex Before();

    [GeneratedRegex(@"(\d{1,3})\s?(?:min|mins|minutes|minute)\b")]
    private static partial Regex Minutes();
}

/// <summary>Has the model read the text when a key is set, held to the same fixed values; otherwise the rules.</summary>
internal sealed partial class MessageIntentReader(AgentModelRunner runner)
{
    internal const string System =
        """
        You read one text message a patient sent to their dental practice and say what they want, using only the allowed
        values. Call submit_intent exactly once. Never invent a preference the message does not state.
        - intent: reschedule (move the visit), cancel (call it off without a new time), running_late, confirm, question
          (anything else they ask), or other.
        - days: weekdays they name for a new time. time_of_day: morning, afternoon, evening or any.
        - after_hour / before_hour: 0-23 on a 24-hour clock, only if stated ("after 3" means 15; "can't make it until 3pm"
          means after_hour 15). "Not able to make it" with a new time, or "is there a space available", is a reschedule.
        - tomorrow: true only if they say tomorrow. week_offset: 1 if they say next week, else 0.
        - minutes_late: only for running_late, if stated.
        - confident: false if the message is ambiguous.
        """;

    private static readonly string[] Intents = ["reschedule", "cancel", "running_late", "confirm", "question", "other"];
    private static readonly string[] Days = ["monday", "tuesday", "wednesday", "thursday", "friday", "saturday", "sunday"];

    public async Task<(MessageIntent Intent, string WrittenBy, Guid? RunId)> ReadAsync(string body, string firstName, string lastName,
        string? nextVisit, CancellationToken token)
    {
        var rules = RuleIntentParser.Parse(body);
        if (!runner.Enabled) return (rules, AgentModelRunner.Rules, null);
        var facts = JsonSerializer.Serialize(new { message = Scrub(body, firstName, lastName), next_visit = nextVisit ?? "none booked" });
        var prompt = new AgentPrompt("message-triage", System, facts, "submit_intent", "Hand back what the patient wants.", new
        {
            type = "object",
            properties = new
            {
                intent = new { type = "string", @enum = Intents },
                days = new { type = "array", items = new { type = "string", @enum = Days } },
                time_of_day = new { type = "string", @enum = MessageIntent.TimesOfDay },
                after_hour = new { type = new[] { "integer", "null" } },
                before_hour = new { type = new[] { "integer", "null" } },
                tomorrow = new { type = "boolean" },
                week_offset = new { type = "integer" },
                minutes_late = new { type = new[] { "integer", "null" } },
                confident = new { type = "boolean" }
            },
            required = new[] { "intent", "days", "time_of_day", "tomorrow", "week_offset", "confident" }
        });
        var ask = await runner.AskAsync(prompt, answer => Convert(answer) is null ? "The intent used a value outside the allowed list." : null, token);
        return ask.Answer is JsonElement answer && Convert(answer) is { } intent ? (intent, ask.WrittenBy, ask.RunId) : (rules, AgentModelRunner.Rules, ask.RunId);
    }

    internal static MessageIntent? Convert(JsonElement answer)
    {
        try
        {
            var kind = answer.GetProperty("intent").GetString() switch
            {
                "reschedule" => IntentKind.Reschedule,
                "cancel" => IntentKind.Cancel,
                "running_late" => IntentKind.RunningLate,
                "confirm" => IntentKind.Confirm,
                "question" => IntentKind.Question,
                "other" => IntentKind.Other,
                _ => (IntentKind?)null
            };
            var time = answer.GetProperty("time_of_day").GetString() ?? "";
            var days = answer.GetProperty("days").EnumerateArray().Select(item => Array.IndexOf(Days, item.GetString())).ToList();
            int? Hour(string name) => answer.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetInt32() : null;
            var after = Hour("after_hour");
            var before = Hour("before_hour");
            var late = Hour("minutes_late");
            var week = answer.GetProperty("week_offset").GetInt32();
            if (kind is null || !MessageIntent.TimesOfDay.Contains(time) || days.Any(day => day < 0) || after is < 0 or > 23 ||
                before is < 0 or > 23 || week is < 0 or > 2 || late is < 0 or > 240)
                return null;
            return new MessageIntent(kind.Value, days.Select(day => (DayOfWeek)((day + 1) % 7)).ToHashSet(), time, after, before,
                answer.GetProperty("tomorrow").GetBoolean(), week, late, answer.GetProperty("confident").GetBoolean());
        }
        catch (Exception error) when (error is KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    /// <summary>Removes the patient's name, phone numbers and email addresses before the text leaves the server.</summary>
    internal static string Scrub(string body, string firstName, string lastName)
    {
        var text = Email().Replace(body, "[email]");
        text = Phone().Replace(text, "[phone]");
        foreach (var name in new[] { firstName, lastName }.Where(name => name.Length > 1))
            text = Regex.Replace(text, $@"\b{Regex.Escape(name)}\b", "[name]", RegexOptions.IgnoreCase);
        return text.Length <= 600 ? text : text[..600];
    }

    [GeneratedRegex(@"[\w.+-]+@[\w-]+\.[\w.-]+")]
    private static partial Regex Email();

    [GeneratedRegex(@"\+?\d[\d\s().-]{6,}\d")]
    private static partial Regex Phone();
}
