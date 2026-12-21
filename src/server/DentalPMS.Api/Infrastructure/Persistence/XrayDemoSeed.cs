using System.IO.Compression;
using System.Security.Cryptography;
using DentalPMS.Api.Features.Imaging;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Infrastructure.Persistence;

/// <summary>
/// X-rays for two showcase patients. Real images come from <c>&lt;scan library&gt;/xrays</c> when present (PNG or JPEG;
/// a name containing "pan", "bw"/"bitewing" or "pa"/"periapical" sets the type). Otherwise simple synthetic radiographs
/// are drawn, clearly placeholders, so the full-mouth series and viewer have something to show.
/// </summary>
internal static class XrayDemoSeed
{
    private static readonly int[] RightBitewing = [2, 3, 4, 5, 28, 29, 30, 31];
    private static readonly int[] LeftBitewing = [12, 13, 14, 15, 18, 19, 20, 21];

    public static async Task ApplyAsync(PmsDbContext database, DateTimeOffset now, string? libraryRoot, CancellationToken token)
    {
        var uploader = DemoSeed.DemoId(1, 10);
        DenparLibrary? denpar = null;
        var used = new HashSet<int>();
        foreach (var (number, missing) in new[] { (106, new[] { 1, 16, 32 }), (102, new[] { 1, 17 }), (301, new[] { 1, 16, 17, 32 }) })
        {
            var patient = DemoSeed.DemoId(7, number);
            if (!await database.Patients.AnyAsync(item => item.Id == patient, token) ||
                await database.ClinicalImages.AnyAsync(item => item.PatientId == patient, token))
                continue;

            var taken = now.AddMonths(-6).AddHours(1);
            denpar ??= DenparLibrary.Open(libraryRoot);
            var library = number == 106 && denpar is null ? LibraryImages(libraryRoot) : [];
            if (denpar is not null)
            {
                // A full-mouth set of real periapicals, each tagged with the teeth the dataset says it shows.
                foreach (var (radiograph, teeth) in DenparLibrary.PickSeries(denpar.Radiographs, missing, used))
                {
                    var bytes = await File.ReadAllBytesAsync(radiograph.Path, token);
                    if (ClinicalImageEndpoints.Detect(bytes) is null || bytes.Length > ClinicalImageEndpoints.MaxBytes) continue;
                    Add(database, patient, uploader, ClinicalImageKind.Periapical, teeth, taken, $"denpar-{radiograph.Id}.jpg", bytes,
                        0.035m, DenparLibrary.Credit + " Scale is approximate.");
                }
            }
            else if (library.Count > 0)
            {
                foreach (var (path, kind) in library)
                {
                    var bytes = await File.ReadAllBytesAsync(path, token);
                    if (ClinicalImageEndpoints.Detect(bytes) is null || bytes.Length > ClinicalImageEndpoints.MaxBytes) continue;
                    var teeth = kind switch
                    {
                        ClinicalImageKind.Panoramic => Enumerable.Range(1, 32).Except(missing).ToArray(),
                        ClinicalImageKind.Bitewing => library.Count(item => item.Kind == kind && string.CompareOrdinal(item.Path, path) < 0) % 2 == 0
                            ? RightBitewing : LeftBitewing,
                        _ => []
                    };
                    Add(database, patient, uploader, kind, teeth, taken, Path.GetFileName(path), bytes,
                        kind == ClinicalImageKind.Panoramic ? 0.1m : null, "Open dataset image used for the demo.");
                }
            }
            else
            {
                Add(database, patient, uploader, ClinicalImageKind.Panoramic, Enumerable.Range(1, 32).Except(missing).ToArray(), taken,
                    "placeholder-panoramic.png", SyntheticXray.Panoramic(missing, number), 0.1m, "Synthetic placeholder image.");
                Add(database, patient, uploader, ClinicalImageKind.Bitewing, RightBitewing, taken, "placeholder-bitewing-right.png",
                    SyntheticXray.Bitewing(number), 0.04m, "Synthetic placeholder image.");
                Add(database, patient, uploader, ClinicalImageKind.Bitewing, LeftBitewing, taken, "placeholder-bitewing-left.png",
                    SyntheticXray.Bitewing(number + 1), 0.04m, "Synthetic placeholder image.");
                if (number == 106)
                {
                    Add(database, patient, uploader, ClinicalImageKind.Periapical, [18, 19, 20], taken, "placeholder-pa-19.png",
                        SyntheticXray.Periapical(number, filled: true, upper: false), 0.04m, "Synthetic placeholder image.");
                    Add(database, patient, uploader, ClinicalImageKind.Periapical, [7, 8, 9, 10], taken, "placeholder-pa-anterior.png",
                        SyntheticXray.Periapical(number + 3, filled: false, upper: true), 0.04m, "Synthetic placeholder image.");
                }
            }
        }

        await database.SaveChangesAsync(token);
    }

    private static List<(string Path, ClinicalImageKind Kind)> LibraryImages(string? root)
    {
        if (string.IsNullOrWhiteSpace(root)) return [];
        var folder = Path.Combine(root, "xrays");
        if (!Directory.Exists(folder)) return [];
        return Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Where(path => path.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ||
                           path.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) ||
                           path.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.Ordinal).Take(12)
            .Select((path, index) =>
            {
                var name = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
                var kind = name.Contains("pan") ? ClinicalImageKind.Panoramic
                    : name.Contains("bitewing") || name.Contains("bw") ? ClinicalImageKind.Bitewing
                    : name.Contains("periapical") || name.Contains("pa") ? ClinicalImageKind.Periapical
                    : index == 0 ? ClinicalImageKind.Panoramic : ClinicalImageKind.Other;
                return (path, kind);
            }).ToList();
    }

    private static void Add(PmsDbContext database, Guid patient, Guid uploader, ClinicalImageKind kind, int[] teeth,
        DateTimeOffset taken, string name, byte[] content, decimal? spacing, string notes)
    {
        var image = new ClinicalImage
        {
            Id = Guid.NewGuid(),
            PatientId = patient,
            Kind = kind,
            Teeth = teeth,
            TakenAt = taken,
            FileName = name,
            ContentType = ClinicalImageEndpoints.Detect(content)!,
            SizeBytes = content.Length,
            Sha256 = Convert.ToHexStringLower(SHA256.HashData(content)),
            Content = content,
            Notes = notes,
            PixelSpacingMm = spacing,
            UploadedById = uploader,
            UploadedAt = taken
        };
        image.Initialize(uploader, taken);
        database.ClinicalImages.Add(image);
    }
}

/// <summary>Draws crude grayscale radiographs: bright enamel and fillings, grey dentin and roots, dark pulp and gaps.</summary>
internal static class SyntheticXray
{
    public static byte[] Panoramic(int[] missing, int seed)
    {
        const int width = 1400, height = 700;
        var pixels = Background(width, height, seed);
        for (var tooth = 1; tooth <= 32; tooth++)
        {
            if (missing.Contains(tooth)) continue;
            var upper = tooth <= 16;
            var position = upper ? tooth - 1 : 32 - tooth; // 0..15 left to right on screen
            var x = 140 + position * 75;
            var curve = Math.Pow((position - 7.5) / 7.5, 2) * 60;
            var molar = position is <= 2 or >= 13;
            var crownY = upper ? 300 - curve * 0.3 : 400 + curve * 0.3;
            DrawTooth(pixels, width, height, x, crownY, molar ? 30 : 22, upper, rootLength: molar ? 150 : 170,
                filled: tooth is 19 or 30 && !missing.Contains(tooth));
        }

        return Png.Encode(width, height, Vignette(pixels, width, height));
    }

    public static byte[] Bitewing(int seed)
    {
        const int width = 800, height = 600;
        var pixels = Background(width, height, seed);
        for (var index = 0; index < 4; index++)
        {
            var x = 110 + index * 190;
            DrawTooth(pixels, width, height, x, 270, 70, upper: true, rootLength: 220, filled: index == 2 && seed % 2 == 0);
            DrawTooth(pixels, width, height, x + 20, 330, 72, upper: false, rootLength: 230, filled: index == 1);
        }

        return Png.Encode(width, height, Vignette(pixels, width, height));
    }

    public static byte[] Periapical(int seed, bool filled, bool upper)
    {
        const int width = 600, height = 800;
        var pixels = Background(width, height, seed);
        for (var index = 0; index < 3; index++)
            DrawTooth(pixels, width, height, 110 + index * 190, upper ? 640 : 160, upper ? 55 : 70, upper, rootLength: 480,
                filled: filled && index == 1);
        return Png.Encode(width, height, Vignette(pixels, width, height));
    }

    private static byte[] Background(int width, int height, int seed)
    {
        var random = new Random(seed);
        var pixels = new byte[width * height];
        for (var index = 0; index < pixels.Length; index++) pixels[index] = (byte)(28 + random.Next(0, 14));
        return pixels;
    }

    private static void DrawTooth(byte[] pixels, int width, int height, double x, double crownY, double halfWidth, bool upper,
        double rootLength, bool filled)
    {
        var direction = upper ? -1 : 1; // roots go up for upper teeth, down for lower
        var crownHeight = halfWidth * 1.6;
        var left = Math.Max(0, (int)(x - halfWidth) - 1);
        var right = Math.Min(width, (int)(x + halfWidth) + 2);
        for (var y = 0; y < height; y++)
            for (var column = left; column < right; column++)
            {
                var dx = column - x;
                var along = (y - crownY) * direction; // 0 at the biting edge, positive toward the root
                if (along < -2 || along > crownHeight + rootLength) continue;
                double shade;
                if (along <= crownHeight)
                {
                    var edge = halfWidth * (0.75 + 0.25 * Math.Sqrt(Math.Max(0, along / crownHeight)));
                    if (Math.Abs(dx) > edge) continue;
                    var enamel = Math.Abs(dx) > edge - 9 || along < 10;
                    shade = enamel ? 215 : 160;
                    if (filled && along < crownHeight * 0.45 && Math.Abs(dx) < halfWidth * 0.45) shade = 252;
                }
                else
                {
                    var rootDepth = (along - crownHeight) / rootLength;
                    var edge = halfWidth * 0.7 * (1 - rootDepth * 0.85);
                    if (Math.Abs(dx) > edge) continue;
                    shade = 140 - rootDepth * 25;
                }

                // The pulp: a dark canal down the middle.
                var pulpWidth = along <= crownHeight ? halfWidth * 0.28 : halfWidth * 0.12 * (1 - (along - crownHeight) / rootLength);
                if (along > crownHeight * 0.35 && Math.Abs(dx) < pulpWidth) shade = 70;
                pixels[y * width + column] = (byte)Math.Max(pixels[y * width + column], shade);
            }
    }

    private static byte[] Vignette(byte[] pixels, int width, int height)
    {
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var dx = (x - width / 2.0) / (width / 2.0);
                var dy = (y - height / 2.0) / (height / 2.0);
                var fade = Math.Clamp(1.15 - 0.45 * (dx * dx + dy * dy), 0.5, 1);
                pixels[y * width + x] = (byte)(pixels[y * width + x] * fade);
            }

        return pixels;
    }
}

/// <summary>A minimal 8-bit grayscale PNG encoder, enough for the placeholder images.</summary>
internal static class Png
{
    private static readonly uint[] Table = Enumerable.Range(0, 256).Select(n =>
    {
        var c = (uint)n;
        for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();

    public static byte[] Encode(int width, int height, byte[] gray)
    {
        using var output = new MemoryStream();
        output.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var header = new byte[13];
        WriteInt(header, 0, width);
        WriteInt(header, 4, height);
        header[8] = 8; // bit depth
        header[9] = 0; // grayscale
        Chunk(output, "IHDR", header);
        using var raw = new MemoryStream();
        using (var zlib = new ZLibStream(raw, CompressionLevel.Optimal, leaveOpen: true))
        {
            for (var y = 0; y < height; y++)
            {
                zlib.WriteByte(0); // no filter
                zlib.Write(gray, y * width, width);
            }
        }

        Chunk(output, "IDAT", raw.ToArray());
        Chunk(output, "IEND", []);
        return output.ToArray();
    }

    private static void Chunk(Stream output, string type, byte[] data)
    {
        var length = new byte[4];
        WriteInt(length, 0, data.Length);
        output.Write(length);
        var typeBytes = System.Text.Encoding.ASCII.GetBytes(type);
        output.Write(typeBytes);
        output.Write(data);
        var crc = 0xFFFFFFFFu;
        foreach (var value in typeBytes.Concat(data)) crc = Table[(crc ^ value) & 0xFF] ^ (crc >> 8);
        var checksum = new byte[4];
        WriteInt(checksum, 0, (int)(crc ^ 0xFFFFFFFFu));
        output.Write(checksum);
    }

    private static void WriteInt(byte[] buffer, int offset, int value)
    {
        buffer[offset] = (byte)(value >> 24);
        buffer[offset + 1] = (byte)(value >> 16);
        buffer[offset + 2] = (byte)(value >> 8);
        buffer[offset + 3] = (byte)value;
    }
}
