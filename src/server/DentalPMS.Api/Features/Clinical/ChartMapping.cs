using DentalPMS.Api.Features.Auth;
using DentalPMS.Api.Features.Patients;
using DentalPMS.Api.Features.Practice;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Clinical;

internal static class ChartMapping
{
    public static void MapChart(this ModelBuilder builder)
    {
        builder.Entity<ToothExamination>(entity =>
        {
            entity.ToTable("tooth_examination", table => table.HasCheckConstraint("ck_examination_number", ToothNotation.ColumnCheck));
            entity.Property(item => item.Id).HasColumnName("id");
            entity.Property(item => item.PatientId).HasColumnName("patient_id");
            entity.Property(item => item.ToothNumber).HasColumnName("tooth_number");
            entity.Property(item => item.ProviderId).HasColumnName("provider_id");
            entity.Property(item => item.ExaminedAt).HasColumnName("examined_at");
            entity.HasIndex(item => new { item.PatientId, item.ToothNumber, item.ExaminedAt });
            entity.HasOne<Patient>().WithMany().HasForeignKey(item => item.PatientId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Provider>().WithMany().HasForeignKey(item => item.ProviderId).OnDelete(DeleteBehavior.Restrict);
        });
        builder.Entity<ToothFinding>(entity =>
        {
            entity.ToTable("tooth_finding", table =>
            {
                table.HasCheckConstraint("ck_finding_number", ToothNotation.ColumnCheck);
                table.HasCheckConstraint("ck_finding_condition",
                    $"condition IN ({string.Join(',', Enum.GetNames<ToothCondition>().Select(name => $"'{name}'"))})");
            });
            entity.Property(item => item.Id).HasColumnName("id");
            entity.Property(item => item.PatientId).HasColumnName("patient_id");
            entity.Property(item => item.ToothNumber).HasColumnName("tooth_number");
            entity.Property(item => item.Condition).HasColumnName("condition").HasConversion<string>().HasMaxLength(32);
            entity.PrimitiveCollection(item => item.Surfaces).HasColumnName("surfaces").ElementType().HasConversion<string>();
            entity.Property(item => item.Note).HasColumnName("note").HasMaxLength(1000);
            entity.Property(item => item.AuthorId).HasColumnName("author_id");
            entity.Property(item => item.RecordedAt).HasColumnName("recorded_at");
            entity.Property(item => item.SupersedesId).HasColumnName("supersedes_id");
            entity.Property(item => item.Resolved).HasColumnName("resolved");
            entity.Property(item => item.ImageId).HasColumnName("image_id");
            entity.Property(item => item.ImageX).HasColumnName("image_x");
            entity.Property(item => item.ImageY).HasColumnName("image_y");
            entity.HasOne<Features.Imaging.ClinicalImage>().WithMany().HasForeignKey(item => item.ImageId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(item => new { item.PatientId, item.ToothNumber, item.RecordedAt });
            entity.HasIndex(item => item.SupersedesId).IsUnique();
            entity.HasOne<ToothFinding>().WithOne().HasForeignKey<ToothFinding>(item => item.SupersedesId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Patient>().WithMany().HasForeignKey(item => item.PatientId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(item => item.Author).WithMany().HasForeignKey(item => item.AuthorId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
