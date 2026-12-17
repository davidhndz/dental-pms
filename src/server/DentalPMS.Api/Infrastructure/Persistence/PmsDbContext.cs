using DentalPMS.Api.Features.Auth;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Infrastructure.Persistence;

public sealed class PmsDbContext(DbContextOptions<PmsDbContext> options)
    : IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>(options)
{
    public DbSet<StaffMember> Staff => Set<StaffMember>();
    public DbSet<SchedulableResource> Resources => Set<SchedulableResource>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.Entity<SchedulableResource>(entity =>
        {
            entity.ToTable("schedulable_resource", table =>
                table.HasCheckConstraint("ck_schedulable_resource_type", "type IN ('Staff', 'Patient', 'Operatory')"));
            entity.Property(resource => resource.Id).HasColumnName("id");
            entity.Property(resource => resource.Type).HasColumnName("type").HasMaxLength(32);
            entity.Property(resource => resource.Active).HasColumnName("active");
        });
        builder.Entity<StaffMember>(entity =>
        {
            entity.ToTable("staff");
            entity.Property(staff => staff.Id).HasColumnName("id");
            entity.Property(staff => staff.IdentityUserId).HasColumnName("identity_user_id");
            entity.Property(staff => staff.ResourceId).HasColumnName("resource_id");
            entity.Property(staff => staff.Name).HasColumnName("name").HasMaxLength(200);
            entity.Property(staff => staff.Active).HasColumnName("active");

            entity.HasOne<ApplicationUser>().WithOne().HasForeignKey<StaffMember>(staff => staff.IdentityUserId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<SchedulableResource>().WithOne().HasForeignKey<StaffMember>(staff => staff.ResourceId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }
}
