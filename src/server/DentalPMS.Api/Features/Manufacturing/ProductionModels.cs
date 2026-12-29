using DentalPMS.Api.Shared;

namespace DentalPMS.Api.Features.Manufacturing;

public sealed class Printer
{
    public Guid Id { get; init; }
    public Guid ResourceId { get; init; }
    public required string Name { get; set; }
    public string[] CompatibilityTags { get; set; } = [];
    public bool Active { get; set; } = true;

    /// <summary>Set when staff remove a printer that has print history, so past jobs still show where they ran.</summary>
    public DateTimeOffset? RemovedAt { get; set; }

    // Telemetry and resin. Everything here is reported by the (simulated) printer or changed by a refill.
    public string? LoadedResinTag { get; set; }
    public decimal TankMl { get; set; }
    public decimal TankCapacityMl { get; set; } = 500;
    public DateOnly? TankExpiresOn { get; set; }
    public int VatPrintCount { get; set; }
    public int VatLifePrints { get; set; } = 150;
    public string TelemetryState { get; set; } = "Idle";
    public DateTimeOffset? LastSeenAt { get; set; }
}

public sealed class PostProcessingStation
{
    public Guid Id { get; init; }
    public Guid ResourceId { get; init; }
    public required string Name { get; set; }
    public bool Active { get; set; } = true;
}

public sealed class StaffQualification
{
    public Guid StaffId { get; init; }
    public ProductionTaskType TaskType { get; init; }
    public required string CompatibilityTag { get; init; }
}

/// <summary>
/// The make-believe design and plan step for appliances that need one. In the demo a simulated design tool
/// "creates" the design and a clinician approves it. Nothing is really designed.
/// </summary>
public enum DesignStatus
{
    None,
    Designing,
    Review,
    Approved
}

public sealed class FabricationRequirement : VersionedRecord
{
    public Guid Id { get; init; }
    public Guid TreatmentItemId { get; init; }
    public Guid? DeliveryAppointmentId { get; set; }
    public DateTimeOffset? RequiredBy { get; set; }
    public DateTimeOffset? InputReadyAt { get; set; }
    public Guid? InputReadyById { get; set; }
    public Guid? ScanId { get; set; }
    public required string CompatibilityTag { get; init; }
    public DesignStatus Design { get; set; }
    public DateTimeOffset? DesignStartedAt { get; set; }
    public DateTimeOffset? DesignApprovedAt { get; set; }
    public Guid? DesignApprovedById { get; set; }
}

public sealed class PrintJob : VersionedRecord
{
    public Guid Id { get; init; }
    public Guid FabricationRequirementId { get; init; }
    public int AttemptNumber { get; init; }
    public PrintJobStatus Status { get; set; }
    public Guid? PrinterId { get; set; }
    public int SetupMinutes { get; set; }

    /// <summary>The part of SetupMinutes the planner added for a resin swap, so planning again doesn't add it twice.</summary>
    public int ResinSwapMinutes { get; set; }
    public int PrintMinutes { get; set; }
    public int UnloadMinutes { get; set; }
    public int PostProcessMinutes { get; set; }
    public DateTimeOffset? PlannedStart { get; set; }
    public DateTimeOffset? PredictedReadyAt { get; set; }
    public DateTimeOffset? ActualSetupAt { get; set; }
    public DateTimeOffset? ActualPrintAt { get; set; }
    public DateTimeOffset? ActualPrintEndAt { get; set; }
    public DateTimeOffset? ActualReleaseAt { get; set; }
    public DateTimeOffset? ActualReadyAt { get; set; }
    public string? OutcomeReason { get; set; }

    /// <summary>Print progress reported by the printer, 0 to 1. Null when no telemetry has arrived.</summary>
    public double? TelemetryProgress { get; set; }
    public DateTimeOffset? TelemetryAt { get; set; }
    public decimal ResinUsedMl { get; set; }
}

public sealed class ProductionTask
{
    public Guid Id { get; init; }
    public Guid PrintJobId { get; init; }
    public ProductionTaskType Type { get; init; }
    public Guid StaffId { get; init; }
    public Guid? StationId { get; init; }
    public DateTimeOffset PlannedStart { get; init; }
    public DateTimeOffset PlannedEnd { get; init; }
    public DateTimeOffset? ActualStart { get; set; }
    public DateTimeOffset? ActualEnd { get; set; }
    public ProductionTaskStatus Status { get; set; }
}

public enum ProductionTaskType { Setup, Unload, PostProcess }

public enum ProductionTaskStatus { Planned, InProgress, Completed, Cancelled }

public enum PrintJobStatus { Queued, Scheduled, Setup, Printing, AwaitingUnload, PostProcessing, Ready, Failed, Cancelled }
