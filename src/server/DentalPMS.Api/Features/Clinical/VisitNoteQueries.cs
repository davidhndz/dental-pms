using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Clinical;

internal static class VisitNoteQueries
{
    public static IQueryable<VisitNoteResponse> Project(PmsDbContext database, IQueryable<VisitNote> source, Guid actor)
    {
        return from note in source.AsNoTracking()
               join appointment in database.Appointments on note.AppointmentId equals appointment.Id
               join type in database.AppointmentTypes on appointment.AppointmentTypeId equals type.Id
               join author in database.Staff on note.AuthorId equals author.Id
               select new VisitNoteResponse(
                   note.Id, note.PatientId, note.AppointmentId, appointment.ScheduledStart, type.Name,
                   author.Name, note.CreatedAt, note.UpdatedAt, note.Version,
                   new VisitNoteContent(note.Subjective, note.Objective, note.Assessment, note.Plan),
                   note.SignedAt, database.Staff.Where(item => item.Id == note.SignedById).Select(item => item.Name).FirstOrDefault(),
                   note.SignedAt == null && note.AuthorId == actor,
                   (from addendum in database.VisitNoteAddenda
                    join staff in database.Staff on addendum.AuthorId equals staff.Id
                    where addendum.NoteId == note.Id
                    orderby addendum.CreatedAt, addendum.Id
                    select new VisitNoteAddendumResponse(addendum.Id, addendum.Content, addendum.CreatedAt, staff.Name)).ToList());
    }

    public static Task<VisitNoteResponse> ReadAsync(PmsDbContext database, Guid id, Guid actor, CancellationToken token) =>
        Project(database, database.VisitNotes.Where(item => item.Id == id), actor).SingleAsync(token);
}
