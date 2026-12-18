using DentalPMS.Api.Features.Manufacturing;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Materials;

internal static class MaterialMapping
{
    public static void MapMaterials(this ModelBuilder builder)
    {
        builder.Entity<ResinType>(entity =>
        {
            entity.ToTable("resin_type");
            entity.HasKey(item => item.Tag);
            entity.Property(item => item.Tag).HasColumnName("tag").HasMaxLength(60).ValueGeneratedNever();
            entity.Property(item => item.Name).HasColumnName("name").HasMaxLength(120);
            entity.Property(item => item.CostPerMl).HasColumnName("cost_per_ml").HasPrecision(10, 4);
            entity.Property(item => item.Estimate).HasColumnName("estimate");
        });
        builder.Entity<ResinLot>(entity =>
        {
            entity.ToTable("resin_lot", table =>
                table.HasCheckConstraint("ck_resin_lot_volume", "remaining_ml >= 0 AND remaining_ml <= volume_ml"));
            entity.Property(item => item.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(item => item.ResinTag).HasColumnName("resin_tag").HasMaxLength(60);
            entity.Property(item => item.LotCode).HasColumnName("lot_code").HasMaxLength(40);
            entity.Property(item => item.VolumeMl).HasColumnName("volume_ml").HasPrecision(10, 2);
            entity.Property(item => item.RemainingMl).HasColumnName("remaining_ml").HasPrecision(10, 2);
            entity.Property(item => item.ExpiresOn).HasColumnName("expires_on");
            entity.HasIndex(item => item.LotCode).IsUnique();
            entity.HasOne<ResinType>().WithMany().HasForeignKey(item => item.ResinTag).OnDelete(DeleteBehavior.Restrict);
        });
        builder.Entity<PrinterEvent>(entity =>
        {
            entity.ToTable("printer_event");
            entity.Property(item => item.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(item => item.PrinterId).HasColumnName("printer_id");
            entity.Property(item => item.PrintJobId).HasColumnName("print_job_id");
            entity.Property(item => item.Kind).HasColumnName("kind").HasConversion<string>().HasMaxLength(24);
            entity.Property(item => item.Severity).HasColumnName("severity").HasConversion<string>().HasMaxLength(12);
            entity.Property(item => item.Message).HasColumnName("message").HasMaxLength(300);
            entity.Property(item => item.At).HasColumnName("at");
            entity.HasIndex(item => item.At);
            entity.HasOne<Printer>().WithMany().HasForeignKey(item => item.PrinterId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<PrintJob>().WithMany().HasForeignKey(item => item.PrintJobId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
