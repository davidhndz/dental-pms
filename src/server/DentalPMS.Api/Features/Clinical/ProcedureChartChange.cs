using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Clinical;

public sealed record ProcedureChartChange(bool Confirmed, ToothCondition? Condition, Guid? FindingId, string? Note);

internal static class ProcedureChartChanges
{
    public static async Task<ToothFinding?> StageAsync(PmsDbContext database, Guid patientId, int tooth, ToothSurface[] surfaces,
        ProcedureChartChange change, Guid actor, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (!change.Confirmed || (change.Condition is null && change.FindingId is null) ||
            (change.Condition is ToothCondition condition && !Enum.IsDefined(condition)) ||
            !FieldValues.Optional(change.Note, 1000))
        {
            return null;
        }

        ToothFinding? previous = null;
        if (change.FindingId is Guid findingId)
        {
            previous = await database.ToothFindings.AsNoTracking().SingleOrDefaultAsync(item => item.Id == findingId &&
                item.PatientId == patientId && item.ToothNumber == tooth && !item.Resolved &&
                !database.ToothFindings.Any(revision => revision.SupersedesId == item.Id), cancellationToken);
            if (previous is null)
            {
                return null;
            }
        }

        // Completing work on a note-only finding resolves the note, so the condition can stay empty.
        var finalCondition = change.Condition ?? previous?.Condition;
        var finding = new ToothFinding
        {
            Id = Guid.NewGuid(),
            PatientId = patientId,
            ToothNumber = tooth,
            Condition = finalCondition,
            Surfaces = change.Condition switch
            {
                null => previous?.Surfaces ?? [],
                var whole when ToothNotation.WholeTooth(whole) => [],
                _ => surfaces
            },
            Note = FieldValues.TrimmedOrNull(change.Note),
            AuthorId = actor,
            RecordedAt = now,
            SupersedesId = previous?.Id,
            Resolved = change.Condition is null
        };
        database.ToothFindings.Add(finding);
        return finding;
    }
}
