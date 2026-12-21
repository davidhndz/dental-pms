using System.Text;
using System.Text.Json;
using DentalPMS.Api.Features.Appliances;

namespace DentalPMS.Api.Infrastructure.Persistence;

/// <summary>
/// Demo only: a local folder of real intraoral scans, such as an unzipped Teeth3DS download, named
/// <c>&lt;id&gt;_upper.obj</c> or <c>&lt;id&gt;_lower.obj</c> anywhere below the root. The showcase seed gives each
/// patient one of them instead of a placeholder. Picks are stable: the same folder always gives the same scans.
/// </summary>
internal sealed class ShowcaseScanLibrary
{
    private static readonly string[] Extensions = [".obj", ".stl", ".ply"];
    private readonly Dictionary<string, string[]> byArch;

    private ShowcaseScanLibrary(Dictionary<string, string[]> byArch) => this.byArch = byArch;

    /// <summary>The library under <paramref name="root"/>, or null when the folder is missing or holds no scans.</summary>
    public static ShowcaseScanLibrary? Open(string? root)
    {
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) return null;
        var files = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Where(path => Extensions.Contains(Path.GetExtension(path).ToLowerInvariant()))
            .Select(path => (Path: path, Arch: ArchOf(path)))
            .Where(item => item.Arch is not null && new FileInfo(item.Path).Length <= ScanFormat.MaxBytes)
            .GroupBy(item => item.Arch!)
            .ToDictionary(group => group.Key,
                group => group.Select(item => item.Path).OrderBy(path => Path.GetFileName(path), StringComparer.Ordinal).ToArray());
        return files.Count == 0 ? null : new ShowcaseScanLibrary(files);
    }

    /// <summary>
    /// The <paramref name="index"/>th scan of the wanted jaw, or of the other jaw when this one has none. Returns null
    /// when the file is not a valid scan.
    /// </summary>
    /// <summary>The Teeth3DS ids of the library's scans of one arch, in file order.</summary>
    public IEnumerable<string> SourceIds(string arch) =>
        byArch.GetValueOrDefault(arch, []).Select(path => Path.GetFileNameWithoutExtension(path).Split('_')[0]);

    /// <summary>A specific Teeth3DS scan by its id, such as the demo patient's.</summary>
    public LibraryScan? PickSource(string source)
    {
        foreach (var (arch, files) in byArch)
        {
            var index = Array.FindIndex(files, path => Path.GetFileName(path).StartsWith(source + "_", StringComparison.OrdinalIgnoreCase));
            if (index >= 0) return Pick(arch, index);
        }

        return null;
    }

    public LibraryScan? Pick(string arch, int index)
    {
        if (!byArch.TryGetValue(arch, out var files))
        {
            (arch, files) = byArch.First();
        }

        var path = files[index % files.Length];
        var content = File.ReadAllBytes(path);
        var format = ScanFormat.Detect(path, content);
        if (format is null) return null;
        var map = format == "obj" ? ToothMap(path, content) : null;
        // A labelled scan is a Teeth3DS case: keep its id (the file name before _upper/_lower) so it can be traced.
        var source = map is null ? null : Path.GetFileNameWithoutExtension(path).Split('_')[0];
        return new LibraryScan(content, format, arch, map, source);
    }

    /// <summary>
    /// Turns Teeth3DS labels, an FDI tooth number per vertex in <c>&lt;scan&gt;.json</c> beside the mesh, into one
    /// Universal number per triangle in file order (0 for gum). Null when there is no label file or it does not fit.
    /// </summary>
    internal static byte[]? ToothMap(string path, byte[] obj)
    {
        var labelPath = Path.ChangeExtension(path, ".json");
        if (!File.Exists(labelPath)) return null;
        int[] labels;
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllBytes(labelPath));
            if (!document.RootElement.TryGetProperty("labels", out var array) || array.ValueKind != JsonValueKind.Array) return null;
            labels = array.EnumerateArray().Select(item => item.GetInt32()).ToArray();
        }
        catch (Exception exception) when (exception is JsonException or FormatException or InvalidOperationException)
        {
            return null;
        }

        var faces = new List<byte>();
        var vertices = 0;
        foreach (var raw in Encoding.ASCII.GetString(obj).Split('\n'))
        {
            var line = raw.AsSpan().Trim();
            if (line.StartsWith("v ")) vertices++;
            if (!line.StartsWith("f ")) continue;
            var corners = line[2..].ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Select(token => int.Parse(token.Split('/')[0], System.Globalization.CultureInfo.InvariantCulture))
                .Select(index => index < 0 ? vertices + index : index - 1).ToArray();
            // A polygon is split into a fan of triangles, the same way the viewer's OBJ reader does.
            for (var corner = 1; corner + 1 < corners.Length; corner++)
            {
                int[] triangle = [corners[0], corners[corner], corners[corner + 1]];
                if (triangle.Any(index => index < 0 || index >= labels.Length)) return null;
                faces.Add(Majority(labels[triangle[0]], labels[triangle[1]], labels[triangle[2]]));
            }
        }

        return vertices == labels.Length && faces.Count > 0 ? faces.ToArray() : null;
    }

    private static byte Majority(int a, int b, int c) => Universal(a == b || a == c ? a : b == c ? b : 0);

    /// <summary>FDI (11 to 48) to Universal (1 to 32). Anything else, including 0 for gum, is 0.</summary>
    internal static byte Universal(int fdi)
    {
        var (quadrant, position) = (fdi / 10, fdi % 10);
        if (position < 1 || position > (quadrant >= 5 ? 5 : 8)) return 0;
        // Primary teeth (FDI quadrants 5 to 8) are the letters A to T, stored as 101 to 120.
        return (byte)(quadrant switch
        {
            1 => 9 - position,
            2 => 8 + position,
            3 => 25 - position,
            4 => 24 + position,
            5 => 106 - position,
            6 => 105 + position,
            7 => 116 - position,
            8 => 115 + position,
            _ => 0
        });
    }

    /// <summary>The jaw a case on this Universal tooth needs, or alternating jaws when there is no tooth.</summary>
    public static string ArchFor(int? tooth, int number) =>
        tooth is int known ? (Features.Clinical.ToothNotation.Upper(known) ? "upper" : "lower") : number % 2 == 0 ? "upper" : "lower";

    private static string? ArchOf(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
        return name.EndsWith("_upper", StringComparison.Ordinal) ? "upper"
            : name.EndsWith("_lower", StringComparison.Ordinal) ? "lower"
            : null;
    }
}

internal sealed record LibraryScan(byte[] Content, string Format, string Arch, byte[]? ToothMap, string? Source = null);
