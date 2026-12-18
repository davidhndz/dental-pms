using DentalPMS.Api.Features.Appliances;
using DentalPMS.Api.Features.Auth;
using DentalPMS.Api.Features.Clinical;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Imaging;

/// <summary>
/// A pin a clinician placed on a patient's 3D scan, tied to the chart finding it illustrates. The scan is not split into
/// teeth, so the pin marks a point on the surface and the tooth number is the clinician's choice, copied from the finding.
/// </summary>
public sealed class ScanMarker
{
    public Guid Id { get; init; }
    public Guid ScanId { get; init; }
    public Guid PatientId { get; init; }
    public Guid FindingId { get; init; }
    public int ToothNumber { get; init; }
    public double X { get; init; }
    public double Y { get; init; }
    public double Z { get; init; }
    public double NormalX { get; init; }
    public double NormalY { get; init; }
    public double NormalZ { get; init; }
    public Guid AuthorId { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
}

internal static class ScanMarkerMapping
{
    public static void MapImaging(this ModelBuilder builder)
    {
        builder.Entity<ScanMarker>(entity =>
        {
            entity.ToTable("scan_marker", table =>
                table.HasCheckConstraint("ck_scan_marker_tooth", "tooth_number BETWEEN 1 AND 32"));
            entity.Property(item => item.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(item => item.ScanId).HasColumnName("scan_id");
            entity.Property(item => item.PatientId).HasColumnName("patient_id");
            entity.Property(item => item.FindingId).HasColumnName("finding_id");
            entity.Property(item => item.ToothNumber).HasColumnName("tooth_number");
            entity.Property(item => item.X).HasColumnName("x");
            entity.Property(item => item.Y).HasColumnName("y");
            entity.Property(item => item.Z).HasColumnName("z");
            entity.Property(item => item.NormalX).HasColumnName("normal_x");
            entity.Property(item => item.NormalY).HasColumnName("normal_y");
            entity.Property(item => item.NormalZ).HasColumnName("normal_z");
            entity.Property(item => item.AuthorId).HasColumnName("author_id");
            entity.Property(item => item.CreatedAt).HasColumnName("created_at");
            entity.HasIndex(item => item.ScanId);
            entity.HasOne<PatientScan>().WithMany().HasForeignKey(item => item.ScanId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<ToothFinding>().WithMany().HasForeignKey(item => item.FindingId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<StaffMember>().WithMany().HasForeignKey(item => item.AuthorId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
