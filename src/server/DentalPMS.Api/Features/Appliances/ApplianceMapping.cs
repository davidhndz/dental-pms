using DentalPMS.Api.Features.Auth;
using DentalPMS.Api.Features.Patients;
using DentalPMS.Api.Features.Practice;
using DentalPMS.Api.Features.Treatments;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Appliances;

internal static class ApplianceMapping
{
    public static void MapAppliances(this ModelBuilder builder)
    {
        builder.Entity<ApplianceProfile>(entity =>
        {
            entity.ToTable("appliance_profile", table =>
            {
                table.HasCheckConstraint("ck_appliance_profile_minutes",
                    "setup_minutes BETWEEN 1 AND 1440 AND print_minutes BETWEEN 1 AND 1440 AND " +
                    "unload_minutes BETWEEN 1 AND 1440 AND post_process_minutes BETWEEN 1 AND 1440");
                table.HasCheckConstraint("ck_appliance_profile_buffer", "delivery_buffer_minutes BETWEEN 0 AND 1440");
            });
            entity.Property(item => item.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(item => item.Category).HasColumnName("category").HasMaxLength(60);
            entity.Property(item => item.Material).HasColumnName("material").HasMaxLength(120);
            entity.Property(item => item.CompatibilityTag).HasColumnName("compatibility_tag").HasMaxLength(60);
            entity.Property(item => item.SetupMinutes).HasColumnName("setup_minutes");
            entity.Property(item => item.PrintMinutes).HasColumnName("print_minutes");
            entity.Property(item => item.UnloadMinutes).HasColumnName("unload_minutes");
            entity.Property(item => item.PostProcessMinutes).HasColumnName("post_process_minutes");
            entity.Property(item => item.DeliveryAppointmentTypeId).HasColumnName("delivery_appointment_type_id");
            entity.Property(item => item.DeliveryBufferMinutes).HasColumnName("delivery_buffer_minutes");
            entity.Property(item => item.NeedsDesign).HasColumnName("needs_design");
            entity.Property(item => item.ResinMl).HasColumnName("resin_ml").HasPrecision(10, 2);
            entity.Property(item => item.LabFee).HasColumnName("lab_fee").HasPrecision(10, 2);
            entity.HasOne<ProcedureCatalogItem>().WithOne().HasForeignKey<ApplianceProfile>(item => item.Id)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<AppointmentType>().WithMany().HasForeignKey(item => item.DeliveryAppointmentTypeId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.MapVersion();
        });
        builder.Entity<PatientScan>(entity =>
        {
            entity.ToTable("patient_scan", table =>
            {
                table.HasCheckConstraint("ck_patient_scan_size", "size_bytes BETWEEN 1 AND 52428800");
                table.HasCheckConstraint("ck_patient_scan_arch", "arch IS NULL OR arch IN ('upper', 'lower')");
            });
            entity.Property(item => item.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(item => item.PatientId).HasColumnName("patient_id");
            entity.Property(item => item.FileName).HasColumnName("file_name").HasMaxLength(200);
            entity.Property(item => item.Format).HasColumnName("format").HasMaxLength(8);
            entity.Property(item => item.SizeBytes).HasColumnName("size_bytes");
            entity.Property(item => item.Sha256).HasColumnName("sha256").HasMaxLength(64);
            entity.Property(item => item.Content).HasColumnName("content");
            entity.Property(item => item.Arch).HasColumnName("arch").HasMaxLength(8);
            entity.Property(item => item.ToothMap).HasColumnName("tooth_map");
            entity.Property(item => item.Compressed).HasColumnName("compressed");
            entity.Property(item => item.UploadedById).HasColumnName("uploaded_by_id");
            entity.Property(item => item.AppointmentId).HasColumnName("appointment_id");
            entity.Property(item => item.UploadedAt).HasColumnName("uploaded_at");
            entity.HasIndex(item => item.PatientId);
            entity.HasOne<Patient>().WithMany().HasForeignKey(item => item.PatientId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<StaffMember>().WithMany().HasForeignKey(item => item.UploadedById).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
