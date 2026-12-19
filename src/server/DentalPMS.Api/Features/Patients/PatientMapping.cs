using DentalPMS.Api.Features.Auth;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Patients;

internal static class PatientMapping
{
    public static void MapPatients(this ModelBuilder builder)
    {
        builder.Entity<Patient>(entity =>
        {
            entity.ToTable("patient", table => table.HasCheckConstraint("ck_patient_guarantor_not_self",
                "guarantor_id IS NULL OR guarantor_id <> id"));
            entity.Property(patient => patient.Id).HasColumnName("id");
            entity.Property(patient => patient.ResourceId).HasColumnName("resource_id");
            entity.Property(patient => patient.PatientNumber).HasColumnName("patient_number").HasMaxLength(24);
            entity.Property(patient => patient.FirstName).HasColumnName("first_name").HasMaxLength(100);
            entity.Property(patient => patient.LastName).HasColumnName("last_name").HasMaxLength(100);
            entity.Property(patient => patient.SearchName).HasColumnName("search_name").HasMaxLength(220);
            entity.Property(patient => patient.BirthDate).HasColumnName("birth_date");
            entity.Property(patient => patient.Phone).HasColumnName("phone").HasMaxLength(40);
            entity.Property(patient => patient.Email).HasColumnName("email").HasMaxLength(254);
            entity.Property(patient => patient.ResponsibleParty).HasColumnName("responsible_party").HasMaxLength(200);
            entity.Property(patient => patient.PrimaryProviderId).HasColumnName("primary_provider_id");
            entity.Property(patient => patient.InsuranceCarrier).HasColumnName("insurance_carrier").HasMaxLength(100);
            entity.Property(patient => patient.InsuranceMemberReference).HasColumnName("insurance_member_reference").HasMaxLength(80);
            entity.Property(patient => patient.FeeScheduleId).HasColumnName("fee_schedule_id");
            entity.Property(patient => patient.GuarantorId).HasColumnName("guarantor_id");
            entity.HasOne<Patient>().WithMany().HasForeignKey(patient => patient.GuarantorId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Treatments.FeeSchedule>().WithMany().HasForeignKey(patient => patient.FeeScheduleId).OnDelete(DeleteBehavior.Restrict);
            entity.Property(patient => patient.Active).HasColumnName("active");
            entity.HasIndex(patient => patient.PatientNumber).IsUnique().HasDatabaseName("ux_patient_number");
            entity.HasIndex(patient => patient.SearchName);
            entity.HasIndex(patient => new { patient.LastName, patient.FirstName, patient.Id });
            entity.HasOne(patient => patient.Resource).WithOne().HasForeignKey<Patient>(patient => patient.ResourceId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(patient => patient.PrimaryProvider).WithMany()
                .HasForeignKey(patient => patient.PrimaryProviderId).OnDelete(DeleteBehavior.Restrict);
            entity.MapVersion();
        });
        builder.Entity<MedicalHistoryEntry>(entity =>
        {
            entity.ToTable("medical_history_entry", table => table.HasCheckConstraint(
                "ck_medical_history_type", "type IN ('Condition','Allergy','Medication','Alert')"));
            entity.Property(entry => entry.Id).HasColumnName("id");
            entity.Property(entry => entry.PatientId).HasColumnName("patient_id");
            entity.Property(entry => entry.Type).HasColumnName("type").HasConversion<string>().HasMaxLength(20);
            entity.Property(entry => entry.Text).HasColumnName("text").HasMaxLength(1000);
            entity.Property(entry => entry.Active).HasColumnName("active");
            entity.Property(entry => entry.AuthorId).HasColumnName("author_id");
            entity.Property(entry => entry.RecordedAt).HasColumnName("recorded_at");
            entity.Property(entry => entry.SupersedesId).HasColumnName("supersedes_id");
            entity.Property(entry => entry.ReviewedById).HasColumnName("reviewed_by_id");
            entity.HasIndex(entry => new { entry.PatientId, entry.RecordedAt });
            entity.HasOne<Patient>().WithMany().HasForeignKey(entry => entry.PatientId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(entry => entry.Author).WithMany().HasForeignKey(entry => entry.AuthorId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<StaffMember>().WithMany().HasForeignKey(entry => entry.ReviewedById)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<MedicalHistoryEntry>().WithOne().HasForeignKey<MedicalHistoryEntry>(entry => entry.SupersedesId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(entry => entry.SupersedesId).HasDatabaseName("ux_medical_history_supersedes");
        });
    }
}
