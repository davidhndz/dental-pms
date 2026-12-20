using System.IO.Compression;
using System.Xml.Linq;

namespace DentalPMS.Api.Infrastructure.Persistence;

/// <summary>
/// Reads the DenPAR periapical dataset (Rasnayaka et al., Scientific Data 2025, CC BY 4.0) from the scan library:
/// its spreadsheet lists, for each radiograph, the FDI numbers of the teeth it shows. Used only to give demo patients
/// a realistic full-mouth series; the images come from different people and stand in for one patient.
/// </summary>
internal sealed class DenparLibrary
{
    public const string Credit =
        "DenPAR open dataset (Rasnayaka et al., Scientific Data 2025, CC BY 4.0), used as a stand-in for the demo.";
    private const string SheetName = "Characteristics of radiographs included.xlsx";

    public sealed record Radiograph(int Id, string Path, int[] Teeth, bool Upper);

    public IReadOnlyList<Radiograph> Radiographs { get; }

    private DenparLibrary(IReadOnlyList<Radiograph> radiographs) => Radiographs = radiographs;

    /// <summary>The ten periapical regions of the demo series, as Universal tooth numbers, upper right round to lower right.</summary>
    public static readonly int[][] Regions =
    [
        [2, 3], [4, 5], [7, 8, 9, 10], [12, 13], [14, 15],
        [18, 19], [20, 21], [23, 24, 25, 26], [28, 29], [30, 31]
    ];

    public static DenparLibrary? Open(string? root)
    {
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) return null;
        var sheet = Directory.EnumerateFiles(root, SheetName, SearchOption.AllDirectories).FirstOrDefault();
        if (sheet is null) return null;
        var folder = Path.GetDirectoryName(sheet)!;
        var images = Directory.EnumerateFiles(folder, "*.jpg", SearchOption.AllDirectories)
            .Where(path => Path.GetFileName(Path.GetDirectoryName(path)) == "Images")
            .GroupBy(path => Path.GetFileNameWithoutExtension(path))
            .ToDictionary(group => group.Key, group => group.First());

        var radiographs = new List<Radiograph>();
        foreach (var row in ReadRows(sheet).Skip(1))
        {
            if (row.Count < 4 || !double.TryParse(row[0], System.Globalization.CultureInfo.InvariantCulture, out var number)) continue;
            var id = (int)number;
            if (!images.TryGetValue(id.ToString(System.Globalization.CultureInfo.InvariantCulture), out var path)) continue;
            var teeth = ToUniversal(row[3]);
            if (teeth is null || teeth.Length == 0) continue;
            radiographs.Add(new Radiograph(id, path, teeth, row[1].Trim().Equals("Upper", StringComparison.OrdinalIgnoreCase)));
        }

        return radiographs.Count == 0 ? null : new DenparLibrary(radiographs);
    }

    /// <summary>FDI to Universal for permanent teeth; null when the list has a baby tooth or anything unexpected.</summary>
    public static int[]? ToUniversal(string fdiList)
    {
        var result = new List<int>();
        foreach (var part in fdiList.Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries))
        {
            // A cell with one tooth is stored as a number, e.g. "48.0".
            if (!double.TryParse(part, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var value) ||
                value != Math.Floor(value)) return null;
            var fdi = (int)value;
            var (quadrant, digit) = (fdi / 10, fdi % 10);
            if (digit is < 1 or > 8) return null;
            int? universal = quadrant switch
            {
                1 => 9 - digit,
                2 => 8 + digit,
                3 => 25 - digit,
                4 => 24 + digit,
                _ => null
            };
            if (universal is null) return null;
            result.Add(universal.Value);
        }

        return result.Distinct().Order().ToArray();
    }

    /// <summary>
    /// One radiograph per region: the one showing most of the region's teeth and fewest of the patient's missing teeth,
    /// skipping any already used. Deterministic, so the demo looks the same every time.
    /// </summary>
    public static List<(Radiograph Image, int[] Teeth)> PickSeries(IReadOnlyList<Radiograph> radiographs, int[] missing, ISet<int> used)
    {
        var picks = new List<(Radiograph, int[])>();
        foreach (var region in Regions)
        {
            var upper = region[0] <= 16;
            var best = radiographs
                .Where(item => item.Upper == upper && !used.Contains(item.Id))
                .Select(item => new
                {
                    Item = item,
                    Covered = item.Teeth.Count(region.Contains),
                    Missing = item.Teeth.Count(missing.Contains),
                    Stray = item.Teeth.Count(tooth => !region.Contains(tooth))
                })
                .Where(item => item.Covered > 0)
                .OrderByDescending(item => item.Covered).ThenBy(item => item.Missing).ThenBy(item => item.Stray).ThenBy(item => item.Item.Id)
                .FirstOrDefault();
            if (best is null) continue;
            used.Add(best.Item.Id);
            picks.Add((best.Item, best.Item.Teeth.Except(missing).ToArray()));
        }

        return picks;
    }

    private static List<List<string>> ReadRows(string path)
    {
        using var archive = ZipFile.OpenRead(path);
        XNamespace main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var strings = new List<string>();
        if (archive.GetEntry("xl/sharedStrings.xml") is { } shared)
        {
            using var stream = shared.Open();
            strings = XDocument.Load(stream).Root!.Elements(main + "si")
                .Select(item => string.Concat(item.Descendants(main + "t").Select(text => text.Value))).ToList();
        }

        var entry = archive.GetEntry("xl/worksheets/sheet1.xml");
        if (entry is null) return [];
        using var sheet = entry.Open();
        var rows = new List<List<string>>();
        foreach (var row in XDocument.Load(sheet).Descendants(main + "row"))
        {
            var cells = new List<string>();
            foreach (var cell in row.Elements(main + "c"))
            {
                var column = Column((string?)cell.Attribute("r") ?? "");
                while (cells.Count < column) cells.Add("");
                var value = cell.Element(main + "v")?.Value ?? string.Concat(cell.Descendants(main + "t").Select(text => text.Value));
                cells.Add((string?)cell.Attribute("t") == "s" && int.TryParse(value, out var index) && index < strings.Count
                    ? strings[index]
                    : value);
            }

            rows.Add(cells);
        }

        return rows;
    }

    private static int Column(string reference)
    {
        var column = 0;
        foreach (var letter in reference.TakeWhile(char.IsLetter)) column = column * 26 + (char.ToUpperInvariant(letter) - 'A' + 1);
        return Math.Max(0, column - 1);
    }
}
