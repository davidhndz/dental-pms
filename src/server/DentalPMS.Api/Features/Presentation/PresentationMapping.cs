using DentalPMS.Api.Features.Appliances;
using DentalPMS.Api.Features.Auth;
using DentalPMS.Api.Features.Patients;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Presentation;

internal static class PresentationMapping
{
    public static void MapPresentations(this ModelBuilder builder)
    {
        builder.Entity<CasePresentation>(entity =>
        {
            entity.ToTable("case_presentation", table => table.HasCheckConstraint("ck_case_presentation_status",
                "status IN ('Draft','Presented','Accepted','Declined')"));
            entity.Property(item => item.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(item => item.PatientId).HasColumnName("patient_id");
            entity.Property(item => item.ScanId).HasColumnName("scan_id");
            entity.Property(item => item.AuthorId).HasColumnName("author_id");
            entity.Property(item => item.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(16);
            entity.Property(item => item.Content).HasColumnName("content").HasColumnType("jsonb");
            entity.Property(item => item.Choices).HasColumnName("choices").HasColumnType("jsonb");
            entity.Property(item => item.SignatureName).HasColumnName("signature_name").HasMaxLength(100);
            entity.Property(item => item.Signature).HasColumnName("signature");
            entity.Property(item => item.DecidedAt).HasColumnName("decided_at");
            entity.Property(item => item.DecidedById).HasColumnName("decided_by_id");
            entity.HasIndex(item => item.PatientId);
            entity.HasOne<Patient>().WithMany().HasForeignKey(item => item.PatientId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<PatientScan>().WithMany().HasForeignKey(item => item.ScanId).OnDelete(DeleteBehavior.SetNull);
            entity.HasOne<StaffMember>().WithMany().HasForeignKey(item => item.AuthorId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<StaffMember>().WithMany().HasForeignKey(item => item.DecidedById).OnDelete(DeleteBehavior.Restrict);
            entity.MapVersion();
        });
        builder.Entity<AgentRun>(entity =>
        {
            entity.ToTable("agent_run");
            entity.Property(item => item.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(item => item.Purpose).HasColumnName("purpose").HasMaxLength(60);
            entity.Property(item => item.Provider).HasColumnName("provider").HasMaxLength(30);
            entity.Property(item => item.Model).HasColumnName("model").HasMaxLength(100);
            entity.Property(item => item.StartedAt).HasColumnName("started_at");
            entity.Property(item => item.DurationMs).HasColumnName("duration_ms");
            entity.Property(item => item.InputTokens).HasColumnName("input_tokens");
            entity.Property(item => item.OutputTokens).HasColumnName("output_tokens");
            entity.Property(item => item.Outcome).HasColumnName("outcome").HasMaxLength(20);
            entity.Property(item => item.Detail).HasColumnName("detail").HasMaxLength(500);
            entity.Property(item => item.Trace).HasColumnName("trace").HasColumnType("jsonb");
            entity.HasIndex(item => item.StartedAt);
        });
    }
}
