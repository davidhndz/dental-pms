namespace DentalPMS.Api.Features.Presentation.Agent;

/// <summary>
/// What a writer may know about the case. It carries no names, numbers that identify the patient, or record ids: items
/// are keyed "item-1", "item-2", and the patient is described only by an age band.
/// </summary>
public sealed record WriterFacts(string AgeBand, IReadOnlyList<WriterItem> Items);

public sealed record WriterItem(
    string Key, int? Tooth, string? Condition, IReadOnlyList<string> Surfaces, string? DoctorNote, string Procedure,
    string Code, string Category, IReadOnlyList<WriterOption> Options);

public sealed record WriterOption(
    string Kind, string Title, bool Available, string? Ready, string? Fitting, string? Fee, string? InsurancePays,
    string? YouPay, int? CoveragePercent, IReadOnlyList<string> Monthly, string? Note);

public sealed record DraftItem(string Key, string Headline, string Explanation, string WhyNow);

public sealed record PresentationDraft(
    IReadOnlyList<DraftItem> Items, string Summary, IReadOnlyList<string> Caveats, string WrittenBy, Guid? RunId,
    string? FallbackReason);

public sealed record TraceStep(string Step, string Detail);

public sealed record ModelResult(
    PresentationDraft? Draft, long InputTokens, long OutputTokens, IReadOnlyList<TraceStep> Trace, string? Problem);

/// <summary>A writer backed by a language model. It only reads the facts it is given and returns a draft.</summary>
public interface IPresentationModel
{
    string Name { get; }
    Task<ModelResult> WriteAsync(WriterFacts facts, CancellationToken token);
}
