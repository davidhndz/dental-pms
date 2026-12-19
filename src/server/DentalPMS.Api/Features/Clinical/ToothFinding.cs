using DentalPMS.Api.Features.Auth;

namespace DentalPMS.Api.Features.Clinical;

public sealed class ToothFinding
{
    public Guid Id { get; init; }
    public Guid PatientId { get; init; }
    public int ToothNumber { get; init; }
    /// <summary>The clinical condition, when there is one. A finding can be just the doctor's note about a tooth.</summary>
    public ToothCondition? Condition { get; init; }
    public ToothSurface[] Surfaces { get; init; } = [];
    public string? Note { get; init; }
    public Guid AuthorId { get; init; }
    public StaffMember Author { get; init; } = null!;
    public DateTimeOffset RecordedAt { get; init; }
    public Guid? SupersedesId { get; init; }
    public bool Resolved { get; init; }
}

public enum ToothCondition
{
    Decay,
    ExistingRestoration,
    Crown,
    Missing
}

public enum ToothSurface
{
    Mesial,
    Distal,
    Facial,
    Lingual,
    Occlusal,
    Incisal
}
