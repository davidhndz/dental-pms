using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Treatments;

internal static class ProcedureCatalogMapping
{
    public static void MapProcedures(this ModelBuilder builder)
    {
        builder.Entity<ProcedureCatalogItem>(entity =>
        {
            entity.ToTable("procedure_catalog", table =>
            {
                table.HasCheckConstraint("ck_procedure_fee", "fee >= 0");
                table.HasCheckConstraint("ck_procedure_duration", "duration_minutes BETWEEN 1 AND 1440");
                table.HasCheckConstraint("ck_procedure_surface", "NOT requires_surface OR requires_tooth");
            });
            entity.Property(item => item.Id).HasColumnName("id");
            entity.Property(item => item.Code).HasColumnName("code").HasMaxLength(20);
            entity.Property(item => item.Name).HasColumnName("name").HasMaxLength(200);
            entity.Property(item => item.Fee).HasColumnName("fee").HasPrecision(12, 2);
            entity.Property(item => item.DurationMinutes).HasColumnName("duration_minutes");
            entity.Property(item => item.RequiresTooth).HasColumnName("requires_tooth");
            entity.Property(item => item.RequiresSurface).HasColumnName("requires_surface");
            entity.Property(item => item.Active).HasColumnName("active");
            entity.HasIndex(item => item.Code).IsUnique().HasDatabaseName("ux_procedure_code");
            entity.MapVersion();
        });
    }
}
