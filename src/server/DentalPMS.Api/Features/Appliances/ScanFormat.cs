namespace DentalPMS.Api.Features.Appliances;

/// <summary>Light sanity checks on an uploaded scan. This catches wrong files, it is not a mesh validator.</summary>
internal static class ScanFormat
{
    public const int MaxBytes = 50 * 1024 * 1024;

    public static string? Detect(string fileName, byte[] content)
    {
        var extension = Path.GetExtension(fileName).TrimStart('.').ToLowerInvariant();
        return extension switch
        {
            "stl" when IsStl(content) => "stl",
            "ply" when StartsWith(content, "ply") => "ply",
            "obj" when IsText(content) => "obj",
            _ => null
        };
    }

    private static bool IsStl(byte[] content)
    {
        if (StartsWith(content, "solid") && IsText(content)) return true;
        if (content.Length < 84) return false;

        var triangles = BitConverter.ToUInt32(content, 80);
        return triangles > 0 && 84L + triangles * 50L == content.Length;
    }

    private static bool StartsWith(byte[] content, string prefix) =>
        content.Length >= prefix.Length && System.Text.Encoding.ASCII.GetString(content, 0, prefix.Length) == prefix;

    private static bool IsText(byte[] content) => !content.AsSpan(0, Math.Min(content.Length, 4096)).Contains((byte)0);
}
