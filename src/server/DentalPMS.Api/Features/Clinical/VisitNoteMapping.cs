using DentalPMS.Api.Features.Auth;
using DentalPMS.Api.Features.Patients;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Clinical;

internal static class VisitNoteMapping
{
    public static void MapVisitNotes(this ModelBuilder builder)
    {
        builder.Entity<VisitNote>(entity =>
        {
            entity.ToTable("clinical_note", table =>
                table.HasCheckConstraint("ck_clinical_note_signature",
                    "(signed_at IS NULL) = (signed_by_id IS NULL) AND (signed_by_id IS NULL OR signed_by_id = author_id)"));
            entity.Property(item => item.Id).HasColumnName("id");
            entity.Property(item => item.PatientId).HasColumnName("patient_id");
            entity.Property(item => item.AppointmentId).HasColumnName("appointment_id");
            entity.Property(item => item.AuthorId).HasColumnName("author_id");
            entity.Property(item => item.Subjective).HasColumnName("subjective").HasMaxLength(4000);
            entity.Property(item => item.Objective).HasColumnName("objective").HasMaxLength(4000);
            entity.Property(item => item.Assessment).HasColumnName("assessment").HasMaxLength(4000);
            entity.Property(item => item.Plan).HasColumnName("plan").HasMaxLength(4000);
            entity.Property(item => item.SignedById).HasColumnName("signed_by_id");
            entity.Property(item => item.SignedAt).HasColumnName("signed_at");
            entity.MapVersion();
            entity.HasIndex(item => item.AppointmentId).IsUnique();
            entity.HasIndex(item => new { item.PatientId, item.CreatedAt });
            entity.HasOne<Patient>().WithMany().HasForeignKey(item => item.PatientId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Appointment>().WithMany().HasForeignKey(item => item.AppointmentId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<StaffMember>().WithMany().HasForeignKey(item => item.AuthorId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<StaffMember>().WithMany().HasForeignKey(item => item.SignedById).OnDelete(DeleteBehavior.Restrict);
        });
        builder.Entity<VisitNoteAddendum>(entity =>
        {
            entity.ToTable("clinical_note_addendum");
            entity.Property(item => item.Id).HasColumnName("id");
            entity.Property(item => item.NoteId).HasColumnName("note_id");
            entity.Property(item => item.AuthorId).HasColumnName("author_id");
            entity.Property(item => item.CreatedAt).HasColumnName("created_at");
            entity.Property(item => item.Content).HasColumnName("content").HasMaxLength(4000);
            entity.HasIndex(item => new { item.NoteId, item.CreatedAt });
            entity.HasOne<VisitNote>().WithMany().HasForeignKey(item => item.NoteId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<StaffMember>().WithMany().HasForeignKey(item => item.AuthorId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
