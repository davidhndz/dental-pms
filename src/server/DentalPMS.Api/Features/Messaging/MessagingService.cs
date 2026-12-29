using System.Globalization;
using DentalPMS.Api.Features.Auth;
using DentalPMS.Api.Features.Notifications;
using DentalPMS.Api.Features.Patients;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Messaging;

/// <summary>Sends messages within consent, sends visit reminders, and acts on replies (C, STOP, START).</summary>
internal sealed class MessagingService(PmsDbContext database, IPatientMessageSender sender, Notifier notifier, TimeProvider clock,
    Agents.AgentSignal agents)
{
    private static readonly string[] ConfirmWords = ["C", "CONFIRM", "CONFIRMED", "YES", "Y"];
    private static readonly string[] StopWords = ["STOP", "STOPALL", "UNSUBSCRIBE", "END", "QUIT", "REVOKE", "OPTOUT"];
    private static readonly string[] StartWords = ["START", "UNSTOP", "SUBSCRIBE"];

    public async Task<ContactPreference> PreferenceAsync(Guid patientId, CancellationToken token) =>
        await database.ContactPreferences.SingleOrDefaultAsync(item => item.PatientId == patientId, token)
        ?? new ContactPreference { PatientId = patientId };

    /// <summary>Why a message cannot go out on a channel, or null if it can.</summary>
    public static string? Blocked(Patient patient, ContactPreference preference, MessageChannel channel) => channel switch
    {
        MessageChannel.Text when string.IsNullOrWhiteSpace(patient.Phone) => "There is no phone number on file.",
        MessageChannel.Text when preference.TextOptedOutAt is not null => "The patient replied STOP. They must reply START to get texts again.",
        MessageChannel.Text when !preference.TextConsent => "The patient has not agreed to texts.",
        MessageChannel.Email when string.IsNullOrWhiteSpace(patient.Email) => "There is no email address on file.",
        MessageChannel.Email when !preference.EmailConsent => "The patient has not agreed to email.",
        _ => null
    };

    public async Task<(PatientMessage? Message, string? Error)> SendAsync(Patient patient, MessageChannel channel, string kind,
        string body, Guid? appointmentId, Guid? actor, CancellationToken token, bool ignoreConsent = false)
    {
        var preference = await PreferenceAsync(patient.Id, token);
        if (!ignoreConsent && Blocked(patient, preference, channel) is { } reason) return (null, reason);
        var (delivered, reference) = await sender.SendAsync(channel,
            channel == MessageChannel.Text ? patient.Phone ?? "" : patient.Email ?? "", body, token);
        var message = new PatientMessage
        {
            Id = Guid.NewGuid(),
            PatientId = patient.Id,
            Direction = MessageDirection.Outbound,
            Channel = channel,
            Kind = kind,
            Body = body,
            AppointmentId = appointmentId,
            SentById = actor,
            At = clock.GetUtcNow(),
            Status = delivered ? MessageStatus.Delivered : MessageStatus.Failed,
            ProviderReference = reference
        };
        database.PatientMessages.Add(message);
        return (message, null);
    }

    /// <summary>A text from the patient. Keywords are handled at once; anything else waits in the inbox.</summary>
    public async Task<PatientMessage> ReceiveAsync(Patient patient, string body, CancellationToken token)
    {
        var now = clock.GetUtcNow();
        var word = new string(body.Trim().ToUpperInvariant().Where(char.IsLetter).ToArray());
        var inbound = new PatientMessage
        {
            Id = Guid.NewGuid(),
            PatientId = patient.Id,
            Direction = MessageDirection.Inbound,
            Channel = MessageChannel.Text,
            Kind = "Reply",
            Body = body.Trim(),
            At = now,
            Status = MessageStatus.Received
        };
        database.PatientMessages.Add(inbound);
        var practice = await database.Practice.AsNoTracking().SingleAsync(token);
        var preference = await database.ContactPreferences.SingleOrDefaultAsync(item => item.PatientId == patient.Id, token);

        if (StopWords.Contains(word))
        {
            preference ??= Add(patient.Id);
            preference.TextOptedOutAt = now;
            preference.UpdatedAt = now;
            preference.Source = "Patient replied STOP";
            inbound.ReadAt = now;
            await SendAsync(patient, MessageChannel.Text, "OptOut",
                $"You won't get more texts from {practice.Name}. Reply START to get them again.", null, null, token, ignoreConsent: true);
        }
        else if (StartWords.Contains(word))
        {
            preference ??= Add(patient.Id);
            preference.TextOptedOutAt = null;
            preference.TextConsent = true;
            preference.UpdatedAt = now;
            preference.Source = "Patient replied START";
            inbound.ReadAt = now;
            await SendAsync(patient, MessageChannel.Text, "OptIn",
                $"You'll get appointment texts from {practice.Name} again. Reply STOP to opt out.", null, null, token, ignoreConsent: true);
        }
        else if (ConfirmWords.Contains(word) && await NextUnconfirmedAsync(patient.Id, now, token) is { } visit)
        {
            visit.ConfirmedAt = now;
            visit.ConfirmedVia = "Text reply";
            inbound.ReadAt = now;
            var zone = TimeZoneInfo.FindSystemTimeZoneById(practice.Timezone);
            await SendAsync(patient, MessageChannel.Text, "Confirmation",
                $"Thanks, {patient.FirstName}. You're confirmed for {When(visit.ScheduledStart, zone)}.", visit.Id, null, token,
                ignoreConsent: true);
        }
        else
        {
            // The scheduling agent reads it in the background and may draft a change for staff to approve.
            database.AgentTriggers.Add(Agents.MessageAgent.Queue(inbound, now));
            agents.Wake();
            await notifier.PublishAsync(new Notice("PatientMessage", $"Message from {patient.FirstName} {patient.LastName}",
                    body.Length > 140 ? body[..140] + "…" : body, $"/messages?patient={patient.Id}", "A patient sent a message."),
                await notifier.InRolesAsync(token, StaffRoles.FrontDesk, StaffRoles.OfficeManager), token);
        }

        return inbound;

        ContactPreference Add(Guid id)
        {
            var created = new ContactPreference { PatientId = id, UpdatedAt = now };
            database.ContactPreferences.Add(created);
            return created;
        }
    }

    private async Task<Appointment?> NextUnconfirmedAsync(Guid patientId, DateTimeOffset now, CancellationToken token)
    {
        var reminded = await database.PatientMessages.AsNoTracking()
            .Where(item => item.PatientId == patientId && item.Kind == "Reminder" && item.AppointmentId != null)
            .OrderByDescending(item => item.At).Select(item => item.AppointmentId).ToListAsync(token);
        var upcoming = await database.Appointments.Where(item => item.PatientId == patientId && item.ScheduledStart > now &&
                item.Status == AppointmentStatus.Scheduled && item.ConfirmedAt == null)
            .OrderBy(item => item.ScheduledStart).ToListAsync(token);
        return upcoming.FirstOrDefault(item => reminded.Contains(item.Id)) ?? upcoming.FirstOrDefault();
    }

    /// <summary>
    /// Texts (or emails, when there is no text consent) each patient with a visit in the next two days who has not
    /// had a reminder for it. Safe to run as often as wanted.
    /// </summary>
    public async Task<int> SendRemindersAsync(CancellationToken token)
    {
        var now = clock.GetUtcNow();
        var practice = await database.Practice.AsNoTracking().SingleAsync(token);
        var zone = TimeZoneInfo.FindSystemTimeZoneById(practice.Timezone);
        var due = await (from visit in database.Appointments
                         join patient in database.Patients on visit.PatientId equals patient.Id
                         join type in database.AppointmentTypes on visit.AppointmentTypeId equals type.Id
                         where visit.Status == AppointmentStatus.Scheduled && visit.ConfirmedAt == null &&
                               visit.ScheduledStart > now.AddHours(2) && visit.ScheduledStart <= now.AddHours(48) &&
                               patient.Active &&
                               !database.PatientMessages.Any(item => item.AppointmentId == visit.Id && item.Kind == "Reminder")
                         select new { visit, patient, Type = type.Name }).ToListAsync(token);
        var sent = 0;
        foreach (var row in due)
        {
            var preference = await PreferenceAsync(row.patient.Id, token);
            var channel = Blocked(row.patient, preference, MessageChannel.Text) is null ? MessageChannel.Text
                : Blocked(row.patient, preference, MessageChannel.Email) is null ? MessageChannel.Email : (MessageChannel?)null;
            if (channel is null) continue;
            var call = string.IsNullOrWhiteSpace(practice.Phone) ? "call us" : $"call {practice.Phone}";
            var body = channel == MessageChannel.Text
                ? $"Hi {row.patient.FirstName}, {practice.Name} here: your {row.Type.ToLowerInvariant()} visit is {When(row.visit.ScheduledStart, zone)}. Reply C to confirm, or {call} to change it. Reply STOP to opt out."
                : $"Hi {row.patient.FirstName}, this is a reminder of your {row.Type.ToLowerInvariant()} visit at {practice.Name} {When(row.visit.ScheduledStart, zone)}. Reply to this email or {call} to confirm or change it.";
            var (message, _) = await SendAsync(row.patient, channel.Value, "Reminder", body, row.visit.Id, null, token);
            if (message is not null) sent++;
        }

        await database.SaveChangesAsync(token);
        return sent;
    }

    internal static string When(DateTimeOffset start, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTime(start, zone);
        return local.ToString("ddd MMM d 'at' h:mm tt", CultureInfo.GetCultureInfo("en-US"));
    }
}

/// <summary>Runs the reminder pass every few minutes when Messaging:Reminders:Enabled is true.</summary>
internal sealed class ReminderWorker(IServiceScopeFactory scopes, IConfiguration configuration, ILogger<ReminderWorker> log)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue("Messaging:Reminders:Enabled", false)) return;
        var minutes = Math.Clamp(configuration.GetValue("Messaging:Reminders:IntervalMinutes", 10), 1, 1440);
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(minutes));
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<MessagingService>().SendRemindersAsync(stoppingToken);
            }
            // A timeout is not a shutdown: only the app stopping may end this loop.
            catch (Exception error) when (!stoppingToken.IsCancellationRequested)
            {
                log.LogWarning(error, "The reminder pass failed; it will try again.");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
