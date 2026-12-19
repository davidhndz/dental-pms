using DentalPMS.Api.Features.Auth;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Messaging;

public sealed record MessageResponse(Guid Id, string Direction, string Channel, string Kind, string Body, DateTimeOffset At,
    string Status, string? SentBy, bool Unread);
public sealed record PreferenceResponse(bool TextConsent, bool EmailConsent, DateTimeOffset? TextOptedOutAt, string? Source,
    DateTimeOffset? UpdatedAt, string? TextBlocked, string? EmailBlocked);
public sealed record ThreadResponse(Guid PatientId, string PatientName, string? Phone, PreferenceResponse Preference,
    IReadOnlyList<MessageResponse> Messages, ThreadVisit? NextVisit, string Sender);
public sealed record ThreadVisit(Guid Id, DateTimeOffset Start, string Type, DateTimeOffset? ConfirmedAt, string? ConfirmedVia);
public sealed record InboxRow(Guid PatientId, string PatientName, string LastMessage, DateTimeOffset LastAt, string LastDirection,
    int Unread);
public sealed record UnconfirmedRow(Guid AppointmentId, Guid PatientId, string PatientName, DateTimeOffset Start, string Type,
    bool Reminded, string? Phone);
public sealed record InboxResponse(IReadOnlyList<InboxRow> Threads, IReadOnlyList<UnconfirmedRow> Unconfirmed, int UnreadTotal);
public sealed record SendRequest(string Body, string? Channel = null);
public sealed record PreferenceRequest(bool TextConsent, bool EmailConsent, string? Source = null);
public sealed record ReplyRequest(string Body);
public sealed record ConfirmRequest(string Via);

internal static class MessagingEndpoints
{
    public static void MapMessagingEndpoints(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("").RequireAuthorization(Permissions.ManageAppointments).WithTags("Messaging");
        group.MapGet("/messages/inbox", InboxAsync);
        group.MapGet("/patients/{id:guid}/messages", ThreadAsync);
        group.MapPost("/patients/{id:guid}/messages", SendAsync);
        group.MapPost("/patients/{id:guid}/messages/read", ReadAsync);
        group.MapPut("/patients/{id:guid}/contact-preferences", PreferencesAsync);
        // Stands in for the texting provider's incoming-message webhook, so the demo can play the patient.
        group.MapPost("/patients/{id:guid}/messages/simulate-reply", SimulateReplyAsync);
        group.MapPost("/messages/send-reminders", RemindersAsync);
        group.MapPost("/appointments/{id:guid}/confirm", ConfirmAsync);
    }

    private static async Task<IResult> InboxAsync(PmsDbContext database, TimeProvider clock, CancellationToken token)
    {
        var latest = await database.PatientMessages.AsNoTracking()
            .GroupBy(item => item.PatientId)
            .Select(group => new
            {
                PatientId = group.Key,
                LastAt = group.Max(item => item.At),
                Unread = group.Count(item => item.Direction == MessageDirection.Inbound && item.ReadAt == null)
            })
            .OrderByDescending(item => item.Unread > 0).ThenByDescending(item => item.LastAt).Take(100).ToListAsync(token);
        var ids = latest.Select(item => item.PatientId).ToArray();
        var last = await database.PatientMessages.AsNoTracking().Where(item => ids.Contains(item.PatientId))
            .GroupBy(item => item.PatientId)
            .Select(group => group.OrderByDescending(item => item.At).First()).ToListAsync(token);
        var names = await database.Patients.AsNoTracking().Where(item => ids.Contains(item.Id))
            .ToDictionaryAsync(item => item.Id, item => item.FirstName + " " + item.LastName, token);
        var threads = latest.Select(item =>
        {
            var message = last.Single(row => row.PatientId == item.PatientId);
            return new InboxRow(item.PatientId, names[item.PatientId], message.Body, message.At, message.Direction.ToString(), item.Unread);
        }).ToList();

        var now = clock.GetUtcNow();
        var unconfirmed = await (from visit in database.Appointments.AsNoTracking()
                                 join patient in database.Patients on visit.PatientId equals patient.Id
                                 join type in database.AppointmentTypes on visit.AppointmentTypeId equals type.Id
                                 where visit.Status == AppointmentStatus.Scheduled && visit.ConfirmedAt == null &&
                                       visit.ScheduledStart > now && visit.ScheduledStart <= now.AddDays(2)
                                 orderby visit.ScheduledStart
                                 select new UnconfirmedRow(visit.Id, patient.Id, patient.FirstName + " " + patient.LastName,
                                     visit.ScheduledStart, type.Name,
                                     database.PatientMessages.Any(item => item.AppointmentId == visit.Id && item.Kind == "Reminder"),
                                     patient.Phone)).Take(100).ToListAsync(token);
        return Results.Ok(new InboxResponse(threads, unconfirmed, threads.Sum(item => item.Unread)));
    }

    private static async Task<IResult> ThreadAsync(Guid id, PmsDbContext database, IPatientMessageSender sender, TimeProvider clock,
        CancellationToken token)
    {
        var patient = await database.Patients.AsNoTracking().SingleOrDefaultAsync(item => item.Id == id, token);
        if (patient is null) return Results.NotFound();
        var preference = await database.ContactPreferences.AsNoTracking().SingleOrDefaultAsync(item => item.PatientId == id, token)
            ?? new ContactPreference { PatientId = id };
        var messages = await (from message in database.PatientMessages.AsNoTracking()
                              where message.PatientId == id
                              join staff in database.Staff on message.SentById equals staff.Id into senders
                              from staff in senders.DefaultIfEmpty()
                              orderby message.At
                              select new MessageResponse(message.Id, message.Direction.ToString(), message.Channel.ToString(),
                                  message.Kind, message.Body, message.At, message.Status.ToString(),
                                  staff == null ? null : staff.Name,
                                  message.Direction == MessageDirection.Inbound && message.ReadAt == null))
            .ToListAsync(token);
        var now = clock.GetUtcNow();
        var next = await (from visit in database.Appointments.AsNoTracking()
                          join type in database.AppointmentTypes on visit.AppointmentTypeId equals type.Id
                          where visit.PatientId == id && visit.ScheduledStart > now && visit.Status == AppointmentStatus.Scheduled
                          orderby visit.ScheduledStart
                          select new ThreadVisit(visit.Id, visit.ScheduledStart, type.Name, visit.ConfirmedAt, visit.ConfirmedVia))
            .FirstOrDefaultAsync(token);
        return Results.Ok(new ThreadResponse(id, $"{patient.FirstName} {patient.LastName}", patient.Phone, Preference(patient, preference),
            messages.TakeLast(200).ToList(), next, sender.Name));
    }

    private static PreferenceResponse Preference(Patients.Patient patient, ContactPreference preference) =>
        new(preference.TextConsent, preference.EmailConsent, preference.TextOptedOutAt, preference.Source,
            preference.UpdatedAt == default ? null : preference.UpdatedAt,
            MessagingService.Blocked(patient, preference, MessageChannel.Text),
            MessagingService.Blocked(patient, preference, MessageChannel.Email));

    private static async Task<IResult> SendAsync(Guid id, SendRequest request, HttpContext context, PmsDbContext database,
        MessagingService messaging, CancellationToken token)
    {
        var body = request.Body?.Trim() ?? "";
        if (body.Length is 0 or > 640) return ApiProblem.Invalid(context, "Write a message up to 640 characters.");
        if (!Enum.TryParse<MessageChannel>(request.Channel ?? "Text", out var channel))
            return ApiProblem.Invalid(context, "Choose text or email.");
        var patient = await database.Patients.AsNoTracking().SingleOrDefaultAsync(item => item.Id == id, token);
        if (patient is null) return Results.NotFound();
        var (message, error) = await messaging.SendAsync(patient, channel, "Manual", body, null, ApiProblem.ActorId(context), token);
        if (message is null) return ApiProblem.Result(context, 409, error!, "MESSAGE_BLOCKED");
        await database.PatientMessages.Where(item => item.PatientId == id && item.ReadAt == null &&
            item.Direction == MessageDirection.Inbound).ExecuteUpdateAsync(set => set.SetProperty(item => item.ReadAt, message.At), token);
        await database.SaveChangesAsync(token);
        return Results.Ok(new { message.Id, status = message.Status.ToString() });
    }

    private static async Task<IResult> ReadAsync(Guid id, PmsDbContext database, TimeProvider clock, CancellationToken token)
    {
        var now = clock.GetUtcNow();
        await database.PatientMessages.Where(item => item.PatientId == id && item.ReadAt == null &&
            item.Direction == MessageDirection.Inbound).ExecuteUpdateAsync(set => set.SetProperty(item => item.ReadAt, now), token);
        return Results.NoContent();
    }

    private static async Task<IResult> PreferencesAsync(Guid id, PreferenceRequest request, HttpContext context, PmsDbContext database,
        TimeProvider clock, CancellationToken token)
    {
        if (!FieldValues.Optional(request.Source, 60)) return ApiProblem.Invalid(context, "Keep the source under 60 characters.");
        var patient = await database.Patients.AsNoTracking().SingleOrDefaultAsync(item => item.Id == id, token);
        if (patient is null) return Results.NotFound();
        var preference = await database.ContactPreferences.SingleOrDefaultAsync(item => item.PatientId == id, token);
        if (preference is null)
        {
            preference = new ContactPreference { PatientId = id };
            database.ContactPreferences.Add(preference);
        }

        // Staff can record consent, but cannot undo a patient's STOP: only the patient's START reply does that.
        if (request.TextConsent && preference.TextOptedOutAt is not null && !preference.TextConsent)
            return ApiProblem.Result(context, 409, "The patient replied STOP. They must reply START to get texts again.", "OPTED_OUT");
        preference.TextConsent = request.TextConsent;
        preference.EmailConsent = request.EmailConsent;
        preference.UpdatedAt = clock.GetUtcNow();
        preference.UpdatedById = ApiProblem.ActorId(context);
        preference.Source = FieldValues.TrimmedOrNull(request.Source) ?? "Recorded by staff";
        await database.SaveChangesAsync(token);
        return Results.Ok(Preference(patient, preference));
    }

    private static async Task<IResult> SimulateReplyAsync(Guid id, ReplyRequest request, HttpContext context, PmsDbContext database,
        MessagingService messaging, CancellationToken token)
    {
        var body = request.Body?.Trim() ?? "";
        if (body.Length is 0 or > 640) return ApiProblem.Invalid(context, "Write a reply up to 640 characters.");
        var patient = await database.Patients.AsNoTracking().SingleOrDefaultAsync(item => item.Id == id, token);
        if (patient is null) return Results.NotFound();
        await messaging.ReceiveAsync(patient, body, token);
        await database.SaveChangesAsync(token);
        return Results.NoContent();
    }

    private static async Task<IResult> RemindersAsync(MessagingService messaging, CancellationToken token) =>
        Results.Ok(new { sent = await messaging.SendRemindersAsync(token) });

    private static async Task<IResult> ConfirmAsync(Guid id, ConfirmRequest request, HttpContext context, PmsDbContext database,
        TimeProvider clock, CancellationToken token)
    {
        if (request.Via is not ("Phone" or "In person" or "Text reply" or "Email reply"))
            return ApiProblem.Invalid(context, "Say how the patient confirmed.");
        var visit = await database.Appointments.SingleOrDefaultAsync(item => item.Id == id, token);
        if (visit is null) return Results.NotFound();
        if (visit.Status != AppointmentStatus.Scheduled)
            return ApiProblem.Result(context, 409, "Only a booked visit can be confirmed.", "INVALID_APPOINTMENT_STATE");
        visit.ConfirmedAt = clock.GetUtcNow();
        visit.ConfirmedVia = request.Via;
        await database.SaveChangesAsync(token);
        return Results.NoContent();
    }
}
