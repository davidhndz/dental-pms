using DentalPMS.Api.Shared;

namespace DentalPMS.Api.Features.Appliances;

/// <summary>
/// Everything the system needs to know to make one kind of appliance. Configured once by an administrator so the
/// office never has to choose tags, durations or visit types when ordering. The profile id is the catalog procedure id.
/// </summary>
public sealed class ApplianceProfile : VersionedRecord
{
    public Guid Id { get; init; }
    public required string Category { get; set; }
    public required string Material { get; set; }
    public required string CompatibilityTag { get; set; }
    public int SetupMinutes { get; set; }
    public int PrintMinutes { get; set; }
    public int UnloadMinutes { get; set; }
    public int PostProcessMinutes { get; set; }
    public Guid DeliveryAppointmentTypeId { get; set; }
    public int DeliveryBufferMinutes { get; set; } = 60;
    public bool NeedsDesign { get; set; }

    /// <summary>Resin one unit uses, in mL. A demo estimate except for crowns.</summary>
    public decimal ResinMl { get; set; }

    /// <summary>What a dental lab would charge for the same appliance, for the savings comparison.</summary>
    public decimal LabFee { get; set; }
}

public sealed class PatientScan
{
    public Guid Id { get; init; }
    public Guid PatientId { get; init; }
    public required string FileName { get; init; }
    public required string Format { get; init; }
    public long SizeBytes { get; init; }
    public required string Sha256 { get; init; }
    public required byte[] Content { get; init; }
    /// <summary>True when Content is gzip; SizeBytes and Sha256 always describe the original file.</summary>
    public bool Compressed { get; init; }

    /// <summary>Which jaw the scan shows, when the uploader says: "upper" or "lower". Optional.</summary>
    public string? Arch { get; init; }

    /// <summary>
    /// Which tooth each triangle belongs to, one byte per triangle in file order: a Universal number from 1 to 32, or
    /// 0 for gum. Only labelled scans have one, such as the demo's Teeth3DS scans; a plain upload does not.
    /// </summary>
    public byte[]? ToothMap { get; init; }
    public Guid UploadedById { get; init; }
    /// <summary>The visit the scan was taken at, when known (set by the scan inbox).</summary>
    public Guid? AppointmentId { get; init; }
    public DateTimeOffset UploadedAt { get; init; }
}

/// <summary>Scans are stored gzip-compressed when that saves real space (OBJ, PLY and ASCII STL shrink a lot).</summary>
public static class ScanStorage
{
    public static (byte[] Content, bool Compressed) Pack(byte[] original)
    {
        using var buffer = new MemoryStream();
        using (var gzip = new System.IO.Compression.GZipStream(buffer, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true))
            gzip.Write(original);
        return buffer.Length < original.Length * 0.9 ? (buffer.ToArray(), true) : (original, false);
    }

    public static byte[] Unpack(byte[] content, bool compressed)
    {
        if (!compressed) return content;
        using var input = new System.IO.Compression.GZipStream(new MemoryStream(content), System.IO.Compression.CompressionMode.Decompress);
        using var output = new MemoryStream();
        input.CopyTo(output);
        return output.ToArray();
    }
}
