using DentalPMS.Api.Features.Appliances;
using DentalPMS.Api.Features.Auth;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Features.Treatments;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Manufacturing;

internal static class ProductionMapping
{
    public static void MapProduction(this ModelBuilder builder)
    {
        builder.Entity<Printer>(entity =>
        {
            entity.ToTable("printer");
            entity.Property(item => item.Id).HasColumnName("id");
            entity.Property(item => item.Name).HasColumnName("name").HasMaxLength(120);
            entity.Property(item => item.ResourceId).HasColumnName("resource_id");
            entity.Property(item => item.CompatibilityTags).HasColumnName("compatibility_tags");
            entity.Property(item => item.Active).HasColumnName("active");
            entity.Property(item => item.RemovedAt).HasColumnName("removed_at");
            entity.Property(item => item.LoadedResinTag).HasColumnName("loaded_resin_tag").HasMaxLength(60);
            entity.Property(item => item.TankMl).HasColumnName("tank_ml").HasPrecision(10, 2);
            entity.Property(item => item.TankCapacityMl).HasColumnName("tank_capacity_ml").HasPrecision(10, 2);
            entity.Property(item => item.TankExpiresOn).HasColumnName("tank_expires_on");
            entity.Property(item => item.VatPrintCount).HasColumnName("vat_print_count");
            entity.Property(item => item.VatLifePrints).HasColumnName("vat_life_prints");
            entity.Property(item => item.TelemetryState).HasColumnName("telemetry_state").HasMaxLength(20);
            entity.Property(item => item.LastSeenAt).HasColumnName("last_seen_at");
            entity.HasOne<SchedulableResource>().WithOne().HasForeignKey<Printer>(item => item.ResourceId)
                .OnDelete(DeleteBehavior.Restrict);
        });
        builder.Entity<PostProcessingStation>(entity =>
        {
            entity.ToTable("post_processing_station");
            entity.Property(item => item.Id).HasColumnName("id");
            entity.Property(item => item.Name).HasColumnName("name").HasMaxLength(120);
            entity.Property(item => item.ResourceId).HasColumnName("resource_id");
            entity.Property(item => item.Active).HasColumnName("active");
            entity.HasOne<SchedulableResource>().WithOne().HasForeignKey<PostProcessingStation>(item => item.ResourceId)
                .OnDelete(DeleteBehavior.Restrict);
        });
        builder.Entity<StaffQualification>(entity =>
        {
            entity.ToTable("staff_qualification");
            entity.HasKey(item => new { item.StaffId, item.TaskType, item.CompatibilityTag });
            entity.Property(item => item.StaffId).HasColumnName("staff_id");
            entity.Property(item => item.TaskType).HasColumnName("task_type").HasConversion<string>().HasMaxLength(20);
            entity.Property(item => item.CompatibilityTag).HasColumnName("compatibility_tag").HasMaxLength(60);
            entity.HasOne<StaffMember>().WithMany().HasForeignKey(item => item.StaffId).OnDelete(DeleteBehavior.Restrict);
        });
        builder.Entity<FabricationRequirement>(entity =>
        {
            entity.ToTable("fabrication_requirement");
            entity.Property(item => item.Id).HasColumnName("id");
            entity.Property(item => item.TreatmentItemId).HasColumnName("treatment_item_id");
            entity.Property(item => item.DeliveryAppointmentId).HasColumnName("delivery_appointment_id");
            entity.Property(item => item.RequiredBy).HasColumnName("required_by");
            entity.Property(item => item.InputReadyAt).HasColumnName("input_ready_at");
            entity.Property(item => item.InputReadyById).HasColumnName("input_ready_by_id");
            entity.Property(item => item.ScanId).HasColumnName("scan_id");
            entity.HasOne<PatientScan>().WithMany().HasForeignKey(item => item.ScanId).OnDelete(DeleteBehavior.Restrict);
            entity.Property(item => item.CompatibilityTag).HasColumnName("compatibility_tag").HasMaxLength(60);
            entity.Property(item => item.Design).HasColumnName("design_status").HasConversion<string>().HasMaxLength(16)
                .HasDefaultValue(DesignStatus.None);
            entity.Property(item => item.DesignStartedAt).HasColumnName("design_started_at");
            entity.Property(item => item.DesignApprovedAt).HasColumnName("design_approved_at");
            entity.Property(item => item.DesignApprovedById).HasColumnName("design_approved_by_id");
            entity.HasOne<TreatmentItem>().WithMany().HasForeignKey(item => item.TreatmentItemId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Appointment>().WithMany().HasForeignKey(item => item.DeliveryAppointmentId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<StaffMember>().WithMany().HasForeignKey(item => item.InputReadyById).OnDelete(DeleteBehavior.Restrict);
            entity.MapVersion();
        });
        builder.Entity<PrintJob>(entity =>
        {
            entity.ToTable("print_job");
            entity.Property(item => item.Id).HasColumnName("id");
            entity.Property(item => item.FabricationRequirementId).HasColumnName("fabrication_requirement_id");
            entity.Property(item => item.AttemptNumber).HasColumnName("attempt_number");
            entity.Property(item => item.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(24);
            entity.Property(item => item.PrinterId).HasColumnName("printer_id");
            entity.Property(item => item.SetupMinutes).HasColumnName("setup_minutes");
            entity.Property(item => item.ResinSwapMinutes).HasColumnName("resin_swap_minutes");
            entity.Property(item => item.PrintMinutes).HasColumnName("print_minutes");
            entity.Property(item => item.UnloadMinutes).HasColumnName("unload_minutes");
            entity.Property(item => item.PostProcessMinutes).HasColumnName("post_process_minutes");
            entity.Property(item => item.PlannedStart).HasColumnName("planned_start");
            entity.Property(item => item.PredictedReadyAt).HasColumnName("predicted_ready_at");
            entity.Property(item => item.ActualSetupAt).HasColumnName("actual_setup_at");
            entity.Property(item => item.ActualPrintAt).HasColumnName("actual_print_at");
            entity.Property(item => item.ActualPrintEndAt).HasColumnName("actual_print_end_at");
            entity.Property(item => item.ActualReleaseAt).HasColumnName("actual_release_at");
            entity.Property(item => item.ActualReadyAt).HasColumnName("actual_ready_at");
            entity.Property(item => item.OutcomeReason).HasColumnName("outcome_reason").HasMaxLength(240);
            entity.Property(item => item.TelemetryProgress).HasColumnName("telemetry_progress");
            entity.Property(item => item.TelemetryAt).HasColumnName("telemetry_at");
            entity.Property(item => item.ResinUsedMl).HasColumnName("resin_used_ml").HasPrecision(10, 2);
            entity.HasIndex(item => new { item.FabricationRequirementId, item.AttemptNumber }).IsUnique();
            entity.HasIndex(item => item.PrinterId).IsUnique().HasDatabaseName("ux_print_job_occupied_printer")
                .HasFilter("actual_setup_at IS NOT NULL AND actual_release_at IS NULL");
            entity.HasOne<FabricationRequirement>().WithMany().HasForeignKey(item => item.FabricationRequirementId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Printer>().WithMany().HasForeignKey(item => item.PrinterId).OnDelete(DeleteBehavior.Restrict);
            entity.MapVersion();
        });
        builder.Entity<ProductionTask>(entity =>
        {
            entity.ToTable("production_task");
            entity.Property(item => item.Id).HasColumnName("id");
            entity.Property(item => item.PrintJobId).HasColumnName("print_job_id");
            entity.Property(item => item.Type).HasColumnName("type").HasConversion<string>().HasMaxLength(20);
            entity.Property(item => item.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(20);
            entity.Property(item => item.StaffId).HasColumnName("staff_id");
            entity.Property(item => item.StationId).HasColumnName("station_id");
            entity.Property(item => item.PlannedStart).HasColumnName("planned_start");
            entity.Property(item => item.PlannedEnd).HasColumnName("planned_end");
            entity.Property(item => item.ActualStart).HasColumnName("actual_start");
            entity.Property(item => item.ActualEnd).HasColumnName("actual_end");
            entity.HasOne<PrintJob>().WithMany().HasForeignKey(item => item.PrintJobId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<StaffMember>().WithMany().HasForeignKey(item => item.StaffId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<PostProcessingStation>().WithMany().HasForeignKey(item => item.StationId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
