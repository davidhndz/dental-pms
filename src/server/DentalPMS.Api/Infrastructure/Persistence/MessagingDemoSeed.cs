using DentalPMS.Api.Features.Messaging;
using DentalPMS.Api.Features.Scheduling;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Infrastructure.Persistence;

/// <summary>
/// Synthetic consent for the demo patients and two example threads: one confirmed, and one asking to move the visit, which
/// the scheduling agent turns into a suggested change.
/// </summary>
internal static class MessagingDemoSeed
{
    public static async Task ApplyAsync(PmsDbContext database, DateTimeOffset now, CancellationToken token)
    {
        if (await database.ContactPreferences.AnyAsync(token)) return;
        var patients = await database.Patients.AsNoTracking().Where(item => item.Active).OrderBy(item => item.PatientNumber)
            .Select(item => new { item.Id, item.Phone, item.Email, item.FirstName }).ToListAsync(token);
        foreach (var (patient, index) in patients.Select((patient, index) => (patient, index)))
        {
            // Most patients agreed to texts at intake; every seventh did not, and one replied STOP.
            database.ContactPreferences.Add(new ContactPreference
            {
                PatientId = patient.Id,
                TextConsent = patient.Phone is not null && index % 7 != 3,
                EmailConsent = patient.Email is not null,
                TextOptedOutAt = index == 5 ? now.AddDays(-20) : null,
                UpdatedAt = now.AddDays(-30),
                Source = index == 5 ? "Patient replied STOP" : "Intake form (synthetic)"
            });
        }

        // Visits that fit a printed appliance are left out, so the texting example and the failed-print example in the
        // demo are about different patients and each suggestion can be shown on its own.
        var upcoming = await database.Appointments.Where(item => item.Status == AppointmentStatus.Scheduled &&
                item.ScheduledStart > now && item.ScheduledStart <= now.AddDays(3) &&
                !database.FabricationRequirements.Any(requirement => requirement.DeliveryAppointmentId == item.Id))
            .OrderBy(item => item.ScheduledStart).Take(2).ToListAsync(token);
        if (upcoming.Count > 0)
        {
            var confirmed = upcoming[0];
            confirmed.ConfirmedAt = now.AddHours(-3);
            confirmed.ConfirmedVia = "Text reply";
            Thread(confirmed, [(MessageDirection.Outbound, "Reminder", "Hi, your visit is coming up. Reply C to confirm, or call us to change it. Reply STOP to opt out.", -5),
                (MessageDirection.Inbound, "Reply", "C", -3),
                (MessageDirection.Outbound, "Confirmation", "Thanks. You're confirmed.", -3)]);
        }

        if (upcoming.Count > 1)
            Thread(upcoming[1], [(MessageDirection.Outbound, "Reminder", "Hi, your visit is coming up. Reply C to confirm, or call us to change it. Reply STOP to opt out.", -4),
                (MessageDirection.Inbound, "Reply", "Could I move it to Tuesday afternoon instead? Work is busy.", -1)]);

        await database.SaveChangesAsync(token);

        void Thread(Appointment visit, (MessageDirection Direction, string Kind, string Body, int Hours)[] lines)
        {
            foreach (var line in lines)
            {
                var message = new PatientMessage
                {
                    Id = Guid.NewGuid(),
                    PatientId = visit.PatientId,
                    Direction = line.Direction,
                    Channel = MessageChannel.Text,
                    Kind = line.Kind,
                    Body = line.Body,
                    AppointmentId = line.Kind == "Reply" ? null : visit.Id,
                    At = now.AddHours(line.Hours),
                    Status = line.Direction == MessageDirection.Inbound ? MessageStatus.Received : MessageStatus.Delivered,
                    ReadAt = line.Direction == MessageDirection.Inbound && line.Body == "C" ? now.AddHours(line.Hours) : null
                };
                database.PatientMessages.Add(message);
                // The scheduling agent reads the waiting reply when the app starts, as it would a new text.
                if (line.Direction == MessageDirection.Inbound && line.Body != "C")
                    database.AgentTriggers.Add(Features.Agents.MessageAgent.Queue(message, now));
            }
        }
    }
}
