using DentalPMS.Api.Features.Auth;
using DentalPMS.Api.Features.Clinical;
using DentalPMS.Api.Features.Patients;
using DentalPMS.Api.Features.Practice;
using DentalPMS.Api.Features.Scheduling;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Treatments;

internal static class CompletedProcedureMapping
{
    public static void MapCompletedProcedures(this ModelBuilder builder)
    {
        builder.Entity<CompletedProcedure>(entity =>
        {
            entity.ToTable("completed_procedure", table =>
            {
                table.HasCheckConstraint("ck_completed_fee", "fee_snapshot >= 0");
                table.HasCheckConstraint("ck_completed_tooth", ToothNotation.ColumnCheck);
            });
            entity.Property(item => item.Id).HasColumnName("id");
            entity.Property(item => item.PatientId).HasColumnName("patient_id");
            entity.Property(item => item.AppointmentId).HasColumnName("appointment_id");
            entity.Property(item => item.ProviderId).HasColumnName("provider_id");
            entity.Property(item => item.RecordedById).HasColumnName("recorded_by_id");
            entity.Property(item => item.TreatmentItemId).HasColumnName("treatment_item_id");
            entity.Property(item => item.CatalogId).HasColumnName("catalog_id");
            entity.Property(item => item.ProcedureName).HasColumnName("procedure_name").HasMaxLength(200);
            entity.Property(item => item.ProcedureCode).HasColumnName("procedure_code").HasMaxLength(20);
            entity.Property(item => item.Fee).HasColumnName("fee_snapshot").HasPrecision(12, 2);
            entity.Property(item => item.ToothNumber).HasColumnName("tooth_number");
            entity.PrimitiveCollection(item => item.Surfaces).HasColumnName("surfaces").ElementType().HasConversion<string>();
            entity.Property(item => item.ChartFindingId).HasColumnName("chart_finding_id");
            entity.Property(item => item.CompletedAt).HasColumnName("completed_at");
            entity.Property(item => item.RequestId).HasColumnName("request_id");
            entity.Property(item => item.RequestFingerprint).HasColumnName("request_fingerprint").HasMaxLength(64);
            entity.HasIndex(item => item.RequestId).IsUnique();
            entity.HasIndex(item => item.TreatmentItemId).IsUnique();
            entity.HasIndex(item => new { item.PatientId, item.CompletedAt });
            entity.HasOne<Patient>().WithMany().HasForeignKey(item => item.PatientId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Appointment>().WithMany().HasForeignKey(item => item.AppointmentId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Provider>().WithMany().HasForeignKey(item => item.ProviderId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<StaffMember>().WithMany().HasForeignKey(item => item.RecordedById).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<TreatmentItem>().WithMany().HasForeignKey(item => item.TreatmentItemId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<ProcedureCatalogItem>().WithMany().HasForeignKey(item => item.CatalogId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<ToothFinding>().WithMany().HasForeignKey(item => item.ChartFindingId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
