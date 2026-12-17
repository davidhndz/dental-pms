using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Scheduling;

internal static class ResourceMapping
{
    public static void MapAvailability(this ModelBuilder builder)
    {
        builder.Entity<ResourceAvailability>(entity =>
        {
            entity.ToTable("resource_availability", table =>
                table.HasCheckConstraint("ck_resource_availability_interval", "local_end > local_start"));
            entity.Property(hours => hours.Id).HasColumnName("id");
            entity.Property(hours => hours.ResourceId).HasColumnName("resource_id");
            entity.Property(hours => hours.DayOfWeek).HasColumnName("day_of_week").HasConversion<string>().HasMaxLength(9);
            entity.Property(hours => hours.LocalStart).HasColumnName("local_start");
            entity.Property(hours => hours.LocalEnd).HasColumnName("local_end");
            entity.HasOne<SchedulableResource>().WithMany().HasForeignKey(hours => hours.ResourceId)
                .OnDelete(DeleteBehavior.Restrict);
        });
        builder.Entity<ResourceUnavailability>(entity =>
        {
            entity.ToTable("resource_unavailability", table =>
                table.HasCheckConstraint("ck_resource_unavailability_interval", "end_at > start_at"));
            entity.Property(period => period.Id).HasColumnName("id");
            entity.Property(period => period.ResourceId).HasColumnName("resource_id");
            entity.Property(period => period.StartAt).HasColumnName("start_at");
            entity.Property(period => period.EndAt).HasColumnName("end_at");
            entity.Property(period => period.Reason).HasColumnName("reason").HasMaxLength(200);
            entity.HasIndex(period => new { period.ResourceId, period.StartAt });
            entity.HasOne<SchedulableResource>().WithMany().HasForeignKey(period => period.ResourceId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }
}
