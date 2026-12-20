using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Agents;

public enum ProposalKind
{
    ProductionRecovery,
    ScheduleChange
}

public enum ProposalStatus
{
    Open,
    Applied,
    Dismissed,
    Stale,
    Failed
}

/// <summary>
/// A plan an agent drafted for staff to approve: one to three options, each a list of typed steps plus an optional
/// reply to the patient. Nothing in it has happened yet. Applying runs the chosen option through the same services a
/// person would use, after checking that every record it was based on is unchanged.
/// </summary>
public sealed class AgentProposal : VersionedRecord
{
    public Guid Id { get; init; }
    public ProposalKind Kind { get; init; }
    public ProposalStatus Status { get; set; }
    public Guid PatientId { get; init; }
    /// <summary>The failed print job or the patient's message that started it.</summary>
    public Guid TriggerId { get; init; }
    public required string Title { get; init; }
    public required string Reason { get; init; }
    /// <summary>What the patient wrote, for schedule changes; shown above the options.</summary>
    public string? Quote { get; init; }
    public required string OptionsJson { get; init; }
    public required string BasisJson { get; init; }
    public required string WrittenBy { get; init; }
    public Guid? AgentRunId { get; init; }
    public DateTimeOffset ExpiresAt { get; init; }
    public string? ChosenOption { get; set; }
    public Guid? DecidedById { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public string? Outcome { get; set; }
}

/// <summary>Remembers each failed print or patient message an agent has looked at, so it is handled once.</summary>
public sealed class AgentTrigger
{
    public Guid Id { get; init; }
    public required string Kind { get; init; }
    public Guid TriggerId { get; init; }
    public Guid PatientId { get; init; }
    public DateTimeOffset QueuedAt { get; init; }
    public DateTimeOffset? HandledAt { get; set; }
    public string? Outcome { get; set; }
    public Guid? ProposalId { get; set; }
}

public static class StepKinds
{
    public const string Move = "move";
    public const string Cancel = "cancel";
    public const string Reprint = "reprint";
    public const string Note = "note";
}

/// <summary>One action in an option. Only these kinds exist, and each is run by an existing service.</summary>
public sealed record ProposalStep(
    string Kind, string Summary, Guid? AppointmentId = null, Guid? ExpectedVersion = null, DateTimeOffset? Start = null,
    Guid? ProviderId = null, Guid? OperatoryId = null, Guid? JobId = null, Guid? JobVersion = null, string? Reason = null);

/// <summary>
/// One choice. <see cref="When"/> is the one time the reply may mention (in the practice's time zone, as text), so the
/// reply check can hold the wording to it.
/// </summary>
public sealed record ProposalOption(string Key, string Label, string? Detail, IReadOnlyList<ProposalStep> Steps, string? Reply,
    string? When = null, bool Recommended = false);

/// <summary>A record the plan read, and the version it saw.</summary>
public sealed record ProposalBasis(string Kind, Guid Id, Guid Version);

internal static class AgentMapping
{
    public static void MapAgents(this ModelBuilder builder)
    {
        builder.Entity<AgentProposal>(entity =>
        {
            entity.ToTable("agent_proposal");
            entity.Property(item => item.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(item => item.Kind).HasColumnName("kind").HasConversion<string>().HasMaxLength(24);
            entity.Property(item => item.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(16);
            entity.Property(item => item.PatientId).HasColumnName("patient_id");
            entity.Property(item => item.TriggerId).HasColumnName("trigger_id");
            entity.Property(item => item.Title).HasColumnName("title").HasMaxLength(200);
            entity.Property(item => item.Reason).HasColumnName("reason").HasMaxLength(500);
            entity.Property(item => item.Quote).HasColumnName("quote").HasMaxLength(500);
            entity.Property(item => item.OptionsJson).HasColumnName("options").HasColumnType("jsonb");
            entity.Property(item => item.BasisJson).HasColumnName("basis").HasColumnType("jsonb");
            entity.Property(item => item.WrittenBy).HasColumnName("written_by").HasMaxLength(100);
            entity.Property(item => item.AgentRunId).HasColumnName("agent_run_id");
            entity.Property(item => item.ExpiresAt).HasColumnName("expires_at");
            entity.Property(item => item.ChosenOption).HasColumnName("chosen_option").HasMaxLength(20);
            entity.Property(item => item.DecidedById).HasColumnName("decided_by_id");
            entity.Property(item => item.DecidedAt).HasColumnName("decided_at");
            entity.Property(item => item.Outcome).HasColumnName("outcome").HasMaxLength(600);
            entity.HasIndex(item => new { item.Status, item.Kind });
            entity.HasIndex(item => item.PatientId);
            entity.MapVersion();
        });

        builder.Entity<AgentTrigger>(entity =>
        {
            entity.ToTable("agent_trigger");
            entity.Property(item => item.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(item => item.Kind).HasColumnName("kind").HasMaxLength(24);
            entity.Property(item => item.TriggerId).HasColumnName("trigger_id");
            entity.HasIndex(item => new { item.Kind, item.TriggerId }).IsUnique();
            entity.Property(item => item.PatientId).HasColumnName("patient_id");
            entity.Property(item => item.QueuedAt).HasColumnName("queued_at");
            entity.Property(item => item.HandledAt).HasColumnName("handled_at");
            entity.HasIndex(item => item.HandledAt);
            entity.Property(item => item.Outcome).HasColumnName("outcome").HasMaxLength(300);
            entity.Property(item => item.ProposalId).HasColumnName("proposal_id");
        });
    }
}
