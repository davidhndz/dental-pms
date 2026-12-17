using DentalPMS.Api.Features.Auth;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DentalPMS.Api.Infrastructure.Persistence;

internal static class VersionMapping
{
    public static void MapVersion<T>(this EntityTypeBuilder<T> entity) where T : VersionedRecord
    {
        entity.Property(record => record.Version).HasColumnName("version")
            .HasDefaultValueSql("gen_random_uuid()").IsConcurrencyToken();
        entity.Property(record => record.CreatedById).HasColumnName("created_by_id");
        entity.Property(record => record.UpdatedById).HasColumnName("updated_by_id");
        entity.Property(record => record.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("CURRENT_TIMESTAMP");
        entity.Property(record => record.UpdatedAt).HasColumnName("updated_at").HasDefaultValueSql("CURRENT_TIMESTAMP");
        entity.HasOne<StaffMember>().WithMany().HasForeignKey(record => record.CreatedById)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<StaffMember>().WithMany().HasForeignKey(record => record.UpdatedById)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
