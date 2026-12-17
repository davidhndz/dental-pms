using DentalPMS.Api.Shared;

namespace DentalPMS.Api.Features.Clinical;

public sealed class VisitNote : VersionedRecord
{
    public Guid Id { get; init; }
    public Guid PatientId { get; init; }
    public Guid AppointmentId { get; init; }
    public Guid AuthorId { get; init; }
    public string Subjective { get; private set; } = "";
    public string Objective { get; private set; } = "";
    public string Assessment { get; private set; } = "";
    public string Plan { get; private set; } = "";
    public Guid? SignedById { get; private set; }
    public DateTimeOffset? SignedAt { get; private set; }

    public bool TryEdit(VisitNoteContent content, Guid actor, DateTimeOffset now)
    {
        if (SignedAt is not null || actor != AuthorId)
        {
            return false;
        }

        Subjective = content.Subjective;
        Objective = content.Objective;
        Assessment = content.Assessment;
        Plan = content.Plan;
        MarkChanged(actor, now);
        return true;
    }

    public bool TrySign(Guid actor, DateTimeOffset now)
    {
        if (SignedAt is not null || actor != AuthorId ||
            (string.IsNullOrWhiteSpace(Subjective) && string.IsNullOrWhiteSpace(Objective) &&
                string.IsNullOrWhiteSpace(Assessment) && string.IsNullOrWhiteSpace(Plan)))
        {
            return false;
        }

        SignedById = actor;
        SignedAt = now;
        MarkChanged(actor, now);
        return true;
    }
}

public sealed record VisitNoteContent(string Subjective, string Objective, string Assessment, string Plan);
