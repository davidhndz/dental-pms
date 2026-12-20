using System.Text;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.ScanInbox;

/// <summary>
/// Demo scans from a pretend ScanOS scanner: a few in the inbox at start-up, and a button that sends one more. Uses real
/// Teeth3DS scans from the scan library when present, otherwise a tiny placeholder file.
/// </summary>
internal static class ScanInboxDemo
{
    public static async Task SeedAsync(PmsDbContext database, DateTimeOffset now, string? libraryRoot, CancellationToken token)
    {
        if (await database.ScanInboxItems.AnyAsync(token)) return;
        var people = await database.Patients.AsNoTracking()
            .Where(item => item.Id == DemoSeed.DemoId(7, 103) || item.Id == DemoSeed.DemoId(7, 102) || item.Id == DemoSeed.DemoId(7, 104))
            .ToDictionaryAsync(item => item.Id, token);
        if (people.Count < 3) return;
        var desk = DemoSeed.DemoId(1, 2);
        var library = ShowcaseScanLibrary.Open(libraryRoot);
        var priya = people[DemoSeed.DemoId(7, 103)];
        var jordan = people[DemoSeed.DemoId(7, 102)];
        var marcus = people[DemoSeed.DemoId(7, 104)];

        // Filed on its own: exact name and birth date.
        var (file1, format1, map1, arch1) = Content(library, 101, "upper");
        await ScanInboxEndpoints.ReceiveCoreAsync(database, now.AddHours(-26), "ScanOS", "scanos-demo-1", "Chair 2 scanner",
            $"{priya.LastName}, {priya.FirstName}", priya.BirthDate, arch1, Name("scan-1", library, 101, "upper", format1), format1, file1, map1, now.AddHours(-26), desk, token);
        // Waiting: a typo in the surname.
        var (file2, format2, map2, arch2) = Content(library, 102, "lower");
        await ScanInboxEndpoints.ReceiveCoreAsync(database, now.AddHours(-3), "ScanOS", "scanos-demo-2", "Chair 1 scanner",
            $"{jordan.FirstName} {jordan.LastName[..^1]}", jordan.BirthDate, arch2, Name("scan-2", library, 102, "lower", format2), format2, file2, map2, now.AddHours(-3), desk, token);
        // Waiting: no birth date typed.
        var (file3, format3, map3, arch3) = Content(library, 103, "upper");
        await ScanInboxEndpoints.ReceiveCoreAsync(database, now.AddHours(-2), "ScanOS", "scanos-demo-3", "Chair 1 scanner",
            $"{marcus.FirstName} {marcus.LastName}", null, arch3, Name("scan-3", library, 103, "upper", format3), format3, file3, map3, now.AddHours(-2), desk, token);
        // Waiting: the first scan sent again under a new id.
        await ScanInboxEndpoints.ReceiveCoreAsync(database, now.AddHours(-1), "ScanOS", "scanos-demo-4", "Chair 2 scanner",
            $"{priya.LastName}, {priya.FirstName}", priya.BirthDate, arch1, Name("scan-4", library, 101, "upper", format1), format1, file1, map1, now.AddHours(-1), desk, token);
    }

    /// <summary>One more scan, as if a scanner just sent it, for a random patient with a random kind of match.</summary>
    public static async Task<Guid?> SimulateAsync(PmsDbContext database, DateTimeOffset now, string? libraryRoot, Guid actor, CancellationToken token)
    {
        var patients = await database.Patients.AsNoTracking().Where(item => item.Active)
            .Select(item => new { item.FirstName, item.LastName, item.BirthDate }).ToListAsync(token);
        if (patients.Count == 0) return null;
        var random = Random.Shared;
        var patient = patients[random.Next(patients.Count)];
        var (name, birth) = random.Next(4) switch
        {
            0 => ($"{patient.FirstName} {patient.LastName}", (DateOnly?)patient.BirthDate),
            1 => ($"{patient.LastName}, {patient.FirstName}", patient.BirthDate),
            2 => ($"{patient.FirstName} {(patient.LastName.Length > 3 ? patient.LastName[..^1] : patient.LastName + "e")}", patient.BirthDate),
            _ => ($"{patient.FirstName} {patient.LastName}", null)
        };
        var library = ShowcaseScanLibrary.Open(libraryRoot);
        var arch = random.Next(2) == 0 ? "upper" : "lower";
        var pick = random.Next(20, 140);
        var (content, format, map, picked) = Content(library, pick, arch, unique: now.ToUnixTimeMilliseconds().ToString());
        var item = await ScanInboxEndpoints.ReceiveCoreAsync(database, now, "ScanOS", $"scanos-sim-{Guid.NewGuid():N}", "Chair 1 scanner",
            name, birth, picked, Name("scan", library, pick, arch, format), format, content, map, now, actor, token);
        return item.Id;
    }

    private static (byte[] Content, string Format, byte[]? Map, string Arch) Content(ShowcaseScanLibrary? library, int pick, string arch,
        string? unique = null)
    {
        if (library?.Pick(arch, pick) is { } scan) return (scan.Content, scan.Format, scan.ToothMap, scan.Arch);

        var text = $"solid demo{pick}{unique}\nfacet normal 0 0 1\nouter loop\nvertex 0 0 0\nvertex 10 0 0\nvertex 0 10 0\nendloop\nendfacet\nendsolid\n";
        return (Encoding.ASCII.GetBytes(text), "stl", null, arch);
    }

    /// <summary>Keeps the Teeth3DS id in the file name, so the segmentation service can tell whether the model trained on it.</summary>
    private static string Name(string stem, ShowcaseScanLibrary? library, int pick, string arch, string format) =>
        library?.Pick(arch, pick)?.Source is { } source ? $"{stem}-teeth3ds-{source}.{format}" : $"{stem}.{format}";
}
