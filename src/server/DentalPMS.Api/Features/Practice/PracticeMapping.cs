using DentalPMS.Api.Features.Auth;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Practice;

internal static class PracticeMapping
{
    public static void MapPractice(this ModelBuilder builder)
    {
        builder.Entity<PracticeProfile>(entity =>
        {
            entity.ToTable("practice", table => table.HasCheckConstraint("ck_practice_singleton", "id = 1"));
            entity.Property(practice => practice.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(practice => practice.Name).HasColumnName("name").HasMaxLength(200);
            entity.Property(practice => practice.Timezone).HasColumnName("timezone").HasMaxLength(100);
            entity.Property(practice => practice.Phone).HasColumnName("phone").HasMaxLength(40);
            entity.Property(practice => practice.Email).HasColumnName("email").HasMaxLength(254);
            entity.Property(practice => practice.DailyProductionGoal).HasColumnName("daily_production_goal").HasPrecision(12, 2);
            entity.PrimitiveCollection(practice => practice.ChartFlags).HasColumnName("chart_flags")
                .ElementType().HasConversion<string>();
            entity.MapVersion();
        });
        builder.Entity<PracticeHours>(entity =>
        {
            entity.ToTable("practice_hours", table =>
                table.HasCheckConstraint("ck_practice_hours_interval", "local_end > local_start"));
            entity.Property(hours => hours.Id).HasColumnName("id");
            entity.Property(hours => hours.PracticeId).HasColumnName("practice_id");
            entity.Property(hours => hours.DayOfWeek).HasColumnName("day_of_week").HasConversion<string>().HasMaxLength(9);
            entity.Property(hours => hours.LocalStart).HasColumnName("local_start");
            entity.Property(hours => hours.LocalEnd).HasColumnName("local_end");
            entity.HasOne<PracticeProfile>().WithMany().HasForeignKey(hours => hours.PracticeId)
                .OnDelete(DeleteBehavior.Restrict);
        });
        builder.Entity<Provider>(entity =>
        {
            entity.ToTable("provider");
            entity.Property(provider => provider.Id).HasColumnName("id");
            entity.Property(provider => provider.StaffId).HasColumnName("staff_id");
            entity.Property(provider => provider.DisplayName).HasColumnName("display_name").HasMaxLength(200);
            entity.Property(provider => provider.Active).HasColumnName("active");
            entity.HasOne(provider => provider.Staff).WithOne().HasForeignKey<Provider>(provider => provider.StaffId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.MapVersion();
        });
        builder.Entity<Operatory>(entity =>
        {
            entity.ToTable("operatory");
            entity.Property(operatory => operatory.Id).HasColumnName("id");
            entity.Property(operatory => operatory.ResourceId).HasColumnName("resource_id");
            entity.Property(operatory => operatory.Name).HasColumnName("name").HasMaxLength(200);
            entity.Property(operatory => operatory.Active).HasColumnName("active");
            entity.HasOne(operatory => operatory.Resource).WithOne().HasForeignKey<Operatory>(operatory => operatory.ResourceId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.MapVersion();
        });
        builder.Entity<AppointmentType>(entity =>
        {
            entity.ToTable("appointment_type", table =>
                table.HasCheckConstraint("ck_appointment_type_duration", "default_duration_minutes BETWEEN 1 AND 1440"));
            entity.Property(type => type.Id).HasColumnName("id");
            entity.Property(type => type.Name).HasColumnName("name").HasMaxLength(200);
            entity.Property(type => type.DefaultDurationMinutes).HasColumnName("default_duration_minutes");
            entity.Property(type => type.Active).HasColumnName("active");
            entity.Property(type => type.Color).HasColumnName("color").HasMaxLength(7);
            entity.MapVersion();
        });
    }
}
