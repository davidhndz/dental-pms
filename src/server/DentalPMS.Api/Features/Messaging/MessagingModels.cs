using DentalPMS.Api.Features.Patients;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Messaging;

public enum MessageChannel { Text, Email }
public enum MessageDirection { Outbound, Inbound }
public enum MessageStatus { Sent, Delivered, Failed, Received }

/// <summary>One text or email to or from a patient, kept on the patient's record.</summary>
public sealed class PatientMessage
{
    public Guid Id { get; init; }
    public Guid PatientId { get; init; }
    public MessageDirection Direction { get; init; }
    public MessageChannel Channel { get; init; }
    /// <summary>Reminder, Confirmation, Manual, Reply, OptOut or OptIn.</summary>
    public required string Kind { get; init; }
    public required string Body { get; init; }
    public Guid? AppointmentId { get; init; }
    public Guid? SentById { get; init; }
    public DateTimeOffset At { get; init; }
    public MessageStatus Status { get; set; }
    public string? ProviderReference { get; set; }
    public DateTimeOffset? ReadAt { get; set; }
}

/// <summary>
/// Whether the patient agreed to texts and emails, and whether they replied STOP. Nothing automatic is sent
/// without consent, and an opt-out blocks staff messages on that channel too.
/// </summary>
public sealed class ContactPreference
{
    public Guid PatientId { get; init; }
    public bool TextConsent { get; set; }
    public bool EmailConsent { get; set; }
    public DateTimeOffset? TextOptedOutAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? UpdatedById { get; set; }
    public string? Source { get; set; }

    public bool CanText => TextConsent && TextOptedOutAt is null;
}

internal static class MessagingMapping
{
    public static void MapMessaging(this ModelBuilder builder)
    {
        builder.Entity<PatientMessage>(entity =>
        {
            entity.ToTable("patient_message");
            entity.Property(item => item.Id).HasColumnName("id");
            entity.Property(item => item.PatientId).HasColumnName("patient_id");
            entity.Property(item => item.Direction).HasColumnName("direction").HasConversion<string>().HasMaxLength(10);
            entity.Property(item => item.Channel).HasColumnName("channel").HasConversion<string>().HasMaxLength(10);
            entity.Property(item => item.Kind).HasColumnName("kind").HasMaxLength(20);
            entity.Property(item => item.Body).HasColumnName("body").HasMaxLength(1000);
            entity.Property(item => item.AppointmentId).HasColumnName("appointment_id");
            entity.Property(item => item.SentById).HasColumnName("sent_by_id");
            entity.Property(item => item.At).HasColumnName("at");
            entity.Property(item => item.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(12);
            entity.Property(item => item.ProviderReference).HasColumnName("provider_reference").HasMaxLength(100);
            entity.Property(item => item.ReadAt).HasColumnName("read_at");
            entity.HasOne<Patient>().WithMany().HasForeignKey(item => item.PatientId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Appointment>().WithMany().HasForeignKey(item => item.AppointmentId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(item => new { item.PatientId, item.At });
            entity.HasIndex(item => new { item.AppointmentId, item.Kind });
        });
        builder.Entity<ContactPreference>(entity =>
        {
            entity.ToTable("contact_preference");
            entity.HasKey(item => item.PatientId);
            entity.Property(item => item.PatientId).HasColumnName("patient_id");
            entity.Property(item => item.TextConsent).HasColumnName("text_consent");
            entity.Property(item => item.EmailConsent).HasColumnName("email_consent");
            entity.Property(item => item.TextOptedOutAt).HasColumnName("text_opted_out_at");
            entity.Property(item => item.UpdatedAt).HasColumnName("updated_at");
            entity.Property(item => item.UpdatedById).HasColumnName("updated_by_id");
            entity.Property(item => item.Source).HasColumnName("source").HasMaxLength(60);
            entity.Ignore(item => item.CanText);
            entity.HasOne<Patient>().WithOne().HasForeignKey<ContactPreference>(item => item.PatientId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}

/// <summary>What actually delivers a message. Only a simulated one exists: nothing leaves the app.</summary>
public interface IPatientMessageSender
{
    string Name { get; }
    Task<(bool Delivered, string Reference)> SendAsync(MessageChannel channel, string to, string body, CancellationToken token);
}

/// <summary>Marks every message delivered without sending it anywhere. Swap for a real texting provider later.</summary>
internal sealed class SimulatedMessageSender : IPatientMessageSender
{
    public string Name => "Simulated (nothing is sent)";

    public Task<(bool Delivered, string Reference)> SendAsync(MessageChannel channel, string to, string body,
        CancellationToken token) => Task.FromResult((!string.IsNullOrWhiteSpace(to), $"sim-{Guid.NewGuid():N}"[..16]));
}
