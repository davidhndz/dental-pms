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

    /// <summary>The X-ray or photo the finding was read from, when there is one.</summary>
    public Guid? ImageId { get; init; }

    /// <summary>Where on that image the note is pinned, 0–1 across and down. Both or neither, and only with an image.</summary>
    public double? ImageX { get; init; }
    public double? ImageY { get; init; }
}

/// <summary>The conditions a doctor can flag on a tooth. The practice chooses which show as quick flags.</summary>
public enum ToothCondition
{
    Decay,
    ExistingRestoration,
    Crown,
    Missing,
    Fracture,
    Wear,
    Watch,
    Implant,
    RootCanal,
    Sealant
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
