using DentalPMS.Api.Features.Clinical;
using DentalPMS.Api.Shared;

namespace DentalPMS.Api.Features.Treatments;

public sealed class TreatmentItem : VersionedRecord
{
    public Guid Id { get; init; }
    public Guid PlanId { get; init; }
    public TreatmentPlan Plan { get; init; } = null!;
    public Guid CatalogId { get; init; }
    public required string ProcedureName { get; init; }
    /// <summary>The exact procedure code, chosen for this tooth and these surfaces when the procedure has a family of codes.</summary>
    public string ProcedureCode { get; init; } = "";
    public int? ToothNumber { get; init; }
    public ToothSurface[] Surfaces { get; init; } = [];
    public Guid? FindingId { get; init; }
    public decimal QuotedFee { get; init; }
    public int DurationMinutes { get; init; }
    public TreatmentStatus Status { get; private set; } = TreatmentStatus.Proposed;

    public bool TryTransition(TreatmentStatus next, Guid actor, DateTimeOffset now)
    {
        var allowed = (Status, next) switch
        {
            (TreatmentStatus.Proposed, TreatmentStatus.Accepted or TreatmentStatus.Declined or TreatmentStatus.Cancelled) => true,
            (TreatmentStatus.Accepted, TreatmentStatus.Scheduled or TreatmentStatus.Cancelled) => true,
            (TreatmentStatus.Scheduled, TreatmentStatus.Accepted or TreatmentStatus.Cancelled or TreatmentStatus.Completed) => true,
            _ => false
        };
        if (!allowed)
        {
            return false;
        }

        Status = next;
        MarkChanged(actor, now);
        return true;
    }
}

public enum TreatmentStatus
{
    Proposed,
    Accepted,
    Scheduled,
    Completed,
    Declined,
    Cancelled
}
