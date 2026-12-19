using DentalPMS.Api.Features.Manufacturing;
using DentalPMS.Api.Features.Auth;
using DentalPMS.Api.Features.Patients;
using DentalPMS.Api.Features.Practice;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Scheduling;

internal static class AppointmentMapping
{
    public static void MapAppointments(this ModelBuilder builder)
    {
        builder.Entity<Appointment>(entity =>
        {
            entity.ToTable("appointment", table =>
            {
                table.HasCheckConstraint("ck_appointment_interval", "scheduled_end > scheduled_start");
                table.HasCheckConstraint("ck_appointment_status",
                    "status IN ('Scheduled','CheckedIn','InTreatment','Completed','CheckedOut','Cancelled','NoShow')");
            });
            entity.Property(item => item.Id).HasColumnName("id");
            entity.Property(item => item.PatientId).HasColumnName("patient_id");
            entity.Property(item => item.ProviderId).HasColumnName("provider_id");
            entity.Property(item => item.OperatoryId).HasColumnName("operatory_id");
            entity.Property(item => item.AppointmentTypeId).HasColumnName("appointment_type_id");
            entity.Property(item => item.ScheduledStart).HasColumnName("scheduled_start");
            entity.Property(item => item.ScheduledEnd).HasColumnName("scheduled_end");
            entity.Property(item => item.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(16);
            entity.Property(item => item.ActualArrival).HasColumnName("actual_arrival");
            entity.Property(item => item.ActualStart).HasColumnName("actual_start");
            entity.Property(item => item.ActualEnd).HasColumnName("actual_end");
            entity.Property(item => item.ActualCheckout).HasColumnName("actual_checkout");
            entity.Property(item => item.CancellationReason).HasColumnName("cancellation_reason").HasMaxLength(200);
            entity.Property(item => item.ExamProviderId).HasColumnName("exam_provider_id");
            entity.Property(item => item.ExamStart).HasColumnName("exam_start");
            entity.Property(item => item.ExamEnd).HasColumnName("exam_end");
            entity.Property(item => item.ConfirmedAt).HasColumnName("confirmed_at");
            entity.Property(item => item.ConfirmedVia).HasColumnName("confirmed_via").HasMaxLength(40);
            entity.HasOne<Patient>().WithMany().HasForeignKey(item => item.PatientId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Provider>().WithMany().HasForeignKey(item => item.ProviderId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Operatory>().WithMany().HasForeignKey(item => item.OperatoryId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<AppointmentType>().WithMany().HasForeignKey(item => item.AppointmentTypeId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(item => item.ScheduledStart);
            entity.HasIndex(item => new { item.ProviderId, item.ScheduledStart });
            entity.HasIndex(item => new { item.PatientId, item.ScheduledStart });
            entity.HasIndex(item => new { item.Status, item.ScheduledStart });
            entity.MapVersion();
        });
        builder.Entity<AppointmentStatusEvent>(entity =>
        {
            entity.ToTable("appointment_status_event");
            entity.Property(item => item.Id).HasColumnName("id");
            entity.Property(item => item.AppointmentId).HasColumnName("appointment_id");
            entity.Property(item => item.PreviousStatus).HasColumnName("previous_status").HasConversion<string>().HasMaxLength(16);
            entity.Property(item => item.NewStatus).HasColumnName("new_status").HasConversion<string>().HasMaxLength(16);
            entity.Property(item => item.ChangedById).HasColumnName("changed_by_id");
            entity.Property(item => item.ChangedAt).HasColumnName("changed_at");
            entity.HasOne<Appointment>().WithMany().HasForeignKey(item => item.AppointmentId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<StaffMember>().WithMany().HasForeignKey(item => item.ChangedById).OnDelete(DeleteBehavior.Restrict);
        });
        builder.Entity<ResourceReservation>(entity =>
        {
            entity.ToTable("resource_reservation", table =>
            {
                table.HasCheckConstraint("ck_reservation_interval", "end_at > start_at");
                table.HasCheckConstraint("ck_reservation_one_owner", "num_nonnulls(appointment_id, print_job_id, production_task_id) = 1");
            });
            entity.Property(item => item.PrintJobId).HasColumnName("print_job_id");
            entity.Property(item => item.ProductionTaskId).HasColumnName("production_task_id");
            entity.HasOne<PrintJob>().WithMany().HasForeignKey(item => item.PrintJobId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<ProductionTask>().WithMany().HasForeignKey(item => item.ProductionTaskId).OnDelete(DeleteBehavior.Restrict);
            entity.Property(item => item.Id).HasColumnName("id");
            entity.Property(item => item.ResourceId).HasColumnName("resource_id");
            entity.Property(item => item.AppointmentId).HasColumnName("appointment_id");
            entity.Property(item => item.StartAt).HasColumnName("start_at");
            entity.Property(item => item.EndAt).HasColumnName("end_at");
            entity.Property(item => item.ReleasedAt).HasColumnName("released_at");
            entity.HasOne<Appointment>().WithMany().HasForeignKey(item => item.AppointmentId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<SchedulableResource>().WithMany().HasForeignKey(item => item.ResourceId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
