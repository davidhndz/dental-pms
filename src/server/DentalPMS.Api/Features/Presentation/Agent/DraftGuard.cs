using System.Globalization;
using System.Text.RegularExpressions;

namespace DentalPMS.Api.Features.Presentation.Agent;

/// <summary>
/// Checks a model's draft before anyone sees it. Every price, percentage and clock time in the wording must be copied
/// from the computed options, every item must be covered once, and sales pressure or promises are refused. A rejected
/// draft is replaced by the template wording.
/// </summary>
public static partial class DraftGuard
{
    private static readonly string[] StaffNotes =
        ["dentist", "please check", "please confirm", "please verify", "the wording", "the text", "the screen", "is listed as",
            "background", "the options show", "the draft", "the procedure is", "staff"];

    private static readonly string[] Forbidden =
        ["guarantee", "act now", "limited time", "hurry", "only today", "don't wait", "risk-free", "free of charge"];

    public static string? Problem(PresentationDraft draft, WriterFacts facts)
    {
        var keys = facts.Items.Select(item => item.Key).ToHashSet(StringComparer.Ordinal);
        if (draft.Items.Count != keys.Count || draft.Items.Select(item => item.Key).ToHashSet(StringComparer.Ordinal).SetEquals(keys) is false)
            return "The draft did not cover each treatment exactly once.";

        if (draft.Summary.Length is 0 or > 600 || draft.Caveats.Count > 4 || draft.Caveats.Any(text => text.Length > 240))
            return "The summary or caveats were missing or too long.";
        // Caveats are shown to the patient. A note meant for the dentist or the staff doesn't belong there.
        if (draft.Caveats.Select(text => text.ToLowerInvariant()).FirstOrDefault(text => StaffNotes.Any(text.Contains)) is { } note)
            return $"A caveat was a note to staff, not to the patient: \"{note}\"";

        foreach (var item in draft.Items)
        {
            if (item.Headline.Length is 0 or > 90 || item.Explanation.Length is 0 or > 700 || item.WhyNow.Length > 400)
                return $"The wording for {item.Key} was missing or too long.";
        }

        var options = facts.Items.SelectMany(item => item.Options).ToList();
        var money = options.SelectMany(option => new[] { option.Fee, option.InsurancePays, option.YouPay }
                .Concat(option.Monthly.SelectMany(MoneyIn)))
            .Where(value => value is not null).Select(value => Amount(value!)).OfType<decimal>().ToHashSet();
        var percents = options.Select(option => option.CoveragePercent).OfType<int>().ToHashSet();
        var times = options.SelectMany(option => new[] { option.Ready, option.Fitting })
            .Where(value => value is not null).SelectMany(value => TimeToken().Matches(value!).Select(Normal)).ToHashSet();

        foreach (var text in draft.Items.SelectMany(item => new[] { item.Headline, item.Explanation, item.WhyNow })
                     .Append(draft.Summary).Concat(draft.Caveats))
        {
            var lower = text.ToLowerInvariant();
            if (Forbidden.FirstOrDefault(lower.Contains) is { } word) return $"The wording used \"{word}\".";
            if (Contact().IsMatch(text)) return "The wording included contact details.";

            foreach (Match match in MoneyToken().Matches(text))
            {
                if (Amount(match.Value) is not decimal amount || !money.Contains(amount))
                    return $"The price {match.Value} is not one of the computed amounts.";
            }

            foreach (Match match in PercentToken().Matches(text))
            {
                if (!percents.Contains(int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture)))
                    return $"The percentage {match.Value} is not the plan's coverage.";
            }

            foreach (Match match in TimeToken().Matches(text))
            {
                if (!times.Contains(Normal(match))) return $"The time {match.Value} is not a computed ready or fitting time.";
            }
        }

        return null;
    }

    private static IEnumerable<string> MoneyIn(string text) => MoneyToken().Matches(text).Select(match => match.Value);

    private static decimal? Amount(string text)
    {
        var digits = text.Replace("$", "").Replace(",", "").Trim();
        return decimal.TryParse(digits, NumberStyles.Number, CultureInfo.InvariantCulture, out var value)
            ? Math.Round(value, 2) : null;
    }

    private static string Normal(Match match) =>
        $"{int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture)}:{match.Groups[2].Value}{match.Groups[3].Value.ToUpperInvariant()}";

    [GeneratedRegex(@"\$\s?\d[\d,]*(?:\.\d{1,2})?")]
    private static partial Regex MoneyToken();

    [GeneratedRegex(@"(\d{1,3})\s?%")]
    private static partial Regex PercentToken();

    [GeneratedRegex(@"\b(\d{1,2}):(\d{2})\s?([AaPp][Mm])\b")]
    private static partial Regex TimeToken();

    [GeneratedRegex(@"[\w.+-]+@[\w-]+\.[\w.]+|\(?\d{3}\)?[\s.-]\d{3}[\s.-]\d{4}")]
    private static partial Regex Contact();
}
