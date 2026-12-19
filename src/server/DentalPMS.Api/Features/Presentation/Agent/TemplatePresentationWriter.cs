using DentalPMS.Api.Features.Clinical;

namespace DentalPMS.Api.Features.Presentation.Agent;

/// <summary>
/// Fixed wording built from the doctor's findings. It is the default when no model is configured and the fallback when a
/// model run fails or its draft is rejected, so a presentation always has text.
/// </summary>
public static class TemplatePresentationWriter
{
    public const string Name = "template";

    public static PresentationDraft Write(WriterFacts facts, string? fallbackReason = null)
    {
        var items = facts.Items.Select(Item).ToList();
        var sameDay = facts.Items.SelectMany(item => item.Options)
            .FirstOrDefault(option => option is { Kind: OptionKinds.SameDay, Available: true });
        var summary = "Here are your choices for each treatment, side by side." +
            (sameDay?.Ready is { } ready
                ? $" The printed-here option can be ready {ready}, so you may not need a temporary or a second impression."
                : "") +
            " Prices use your benefits on file and are estimates.";
        return new PresentationDraft(items, summary, Caveats, Name, null, fallbackReason);
    }

    public static readonly IReadOnlyList<string> Caveats =
    [
        "Insurance amounts are estimates from demo benefits, not a promise of payment.",
        "Payment plans are split by the practice, with no interest and no credit check."
    ];

    private static DraftItem Item(WriterItem item)
    {
        var tooth = item.Tooth is int number ? $"Tooth {ToothNotation.Label(number)}" : null;
        var surfaces = item.Surfaces.Count == 0 ? null : Join(item.Surfaces.Select(Surface).ToList());
        var note = string.IsNullOrWhiteSpace(item.DoctorNote) ? "" : $" Doctor's note: {item.DoctorNote.Trim()}";
        var (headline, explanation, why) = item.Condition switch
        {
            "Decay" => (
                $"{tooth ?? "A tooth"}: a cavity",
                $"There is decay{(surfaces is null ? "" : $" on the {surfaces} side")} of this tooth. Decay is a soft spot where bacteria have worn into the hard outer layer.",
                "Small cavities are simpler to fix. If they grow they can reach the nerve and cause pain."),
            "ExistingRestoration" => (
                $"{tooth ?? "A tooth"}: an older filling",
                "This tooth has an older filling that the doctor wants to repair or replace.",
                "Worn or leaking fillings can let new decay start underneath them."),
            "Crown" => (
                $"{tooth ?? "A tooth"}: a crown",
                "This tooth has a crown, a cap that covers the whole tooth.",
                "The doctor recommends replacing it to keep the tooth protected."),
            "Missing" => (
                $"{tooth ?? "A tooth"}: a missing tooth",
                "This tooth is missing.",
                "Over time a gap can let nearby teeth shift and change your bite."),
            "Fracture" => (
                $"{tooth ?? "A tooth"}: a crack",
                "This tooth has a crack or a broken piece.",
                "Cracks tend to spread with chewing. Treating it early can save more of the tooth."),
            "Wear" => (
                $"{tooth ?? "A tooth"}: worn enamel",
                "The hard outer layer of this tooth has worn down, often from grinding or acidic food and drink.",
                "Worn enamel does not grow back, so protecting it now keeps the tooth stronger for longer."),
            "Watch" => (
                $"{tooth ?? "A tooth"}: something to keep an eye on",
                "The doctor noticed something small on this tooth to check again at your next visit.",
                "Watching it lets the doctor act only if it changes."),
            "Implant" => (
                $"{tooth ?? "A tooth"}: an implant",
                "This tooth is an implant, a replacement root that holds a crown.",
                "The doctor recommends work on it to keep it healthy and comfortable."),
            "RootCanal" => (
                $"{tooth ?? "A tooth"}: a root canal tooth",
                "This tooth has had a root canal, so the inside of the tooth was cleaned and sealed.",
                "Teeth with a root canal can be brittle, so they often need a crown to protect them."),
            "Sealant" => (
                $"{tooth ?? "A tooth"}: a sealant",
                "This tooth has a thin protective coating on its chewing surface.",
                "Sealants keep food and bacteria out of deep grooves where cavities often start."),
            _ => (item.Procedure, $"The doctor recommends a {item.Procedure.ToLowerInvariant()}.",
                "The doctor can explain how it helps in your case.")
        };
        return new DraftItem(item.Key, headline, explanation + note, why);
    }

    private static string Surface(string surface) => surface switch
    {
        "Mesial" => "front-facing",
        "Distal" => "back-facing",
        "Facial" => "cheek or lip",
        "Lingual" => "tongue",
        "Occlusal" => "chewing",
        "Incisal" => "biting edge",
        _ => surface.ToLowerInvariant()
    };

    private static string Join(IReadOnlyList<string> parts) =>
        parts.Count == 1 ? parts[0] : string.Join(", ", parts.Take(parts.Count - 1)) + " and " + parts[^1];
}
