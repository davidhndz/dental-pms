using DentalPMS.Api.Features.Billing;
using DentalPMS.Api.Shared;

namespace DentalPMS.Api.Features.Presentation;

/// <summary>
/// A chairside case presentation: the doctor's findings, the options the system built for each treatment, the wording
/// shown to the patient and, once signed, the patient's choices. The content is stored as one JSON snapshot so the record
/// shows exactly what the patient saw, even after prices or schedules change.
/// </summary>
public sealed class CasePresentation : VersionedRecord
{
    public Guid Id { get; init; }
    public Guid PatientId { get; init; }
    public Guid? ScanId { get; init; }
    public Guid AuthorId { get; init; }
    public PresentationStatus Status { get; set; } = PresentationStatus.Draft;
    public required string Content { get; set; }
    public string? Choices { get; set; }
    public string? SignatureName { get; set; }
    public byte[]? Signature { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public Guid? DecidedById { get; set; }
}

public enum PresentationStatus
{
    Draft,
    Presented,
    Accepted,
    Declined
}

/// <summary>One record per attempt to have a model write the patient wording, kept for the "How this was written" view.</summary>
public sealed class AgentRun
{
    public Guid Id { get; init; }
    public required string Purpose { get; init; }
    public required string Provider { get; init; }
    public required string Model { get; init; }
    public DateTimeOffset StartedAt { get; init; }
    public int DurationMs { get; set; }
    public long InputTokens { get; set; }
    public long OutputTokens { get; set; }
    public required string Outcome { get; set; }
    public string? Detail { get; set; }
    public required string Trace { get; set; }
}

public static class OptionKinds
{
    public const string SameDay = "SameDay";
    public const string Lab = "Lab";
    public const string InOffice = "InOffice";
    public const string Defer = "Defer";
}

public sealed record PresentationContent(
    IReadOnlyList<PresentedItem> Items, string Summary, IReadOnlyList<string> Caveats, string WrittenBy,
    Guid? AgentRunId, string? FallbackReason, DateTimeOffset BuiltAt);

public sealed record PresentedItem(
    Guid TreatmentItemId, string Key, Guid? FindingId, int? ToothNumber, string? Condition, IReadOnlyList<string> Surfaces,
    string? DoctorNote, string Procedure, string Code, string Headline, string Explanation, string WhyNow,
    IReadOnlyList<CaseOption> Options);

public sealed record CaseOption(
    string Kind, string Title, string Description, bool Available, DateTimeOffset? ReadyAt, string? ReadyText,
    DateTimeOffset? FittingStart, string? FittingText, BenefitEstimate? Estimate, IReadOnlyList<PaymentOption> Payments,
    string? Note, IReadOnlyList<ProposedTime>? Times = null);

/// <summary>
/// An open time the visit could be booked at, soonest first, found with the booking rules when the options were built.
/// Nothing is held: the time is booked only when front desk books it.
/// </summary>
public sealed record ProposedTime(DateTimeOffset Start, DateTimeOffset End, string ProviderName, string Text);

public sealed record PresentationChoice(Guid TreatmentItemId, string Kind, int Months, string Outcome,
    DateTimeOffset? ReadyAt, DateTimeOffset? FittingStart, Guid? JobId, Guid? AppointmentId, string? PaymentLabel);
