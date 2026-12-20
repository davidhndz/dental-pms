using DentalPMS.Api.Features.Appliances;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DentalPMS.Tests;

// Own class, so its own database: the showcase seeds only once per database.
public sealed class ShowcaseScanLibraryTests(PmsTestHost host) : IClassFixture<PmsTestHost>, IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("scan-library-").FullName;

    [Fact]
    public async Task ProductionShowcase_GivesEachPatientARealScanOfTheJawTheirToothIsIn()
    {
        var upper = WriteLabelledObj("teeth3ds/upper/AAA/AAA_upper.obj");
        var lowers = new[] { Write("teeth3ds/lower/BBB/BBB_lower.stl"), Write("teeth3ds/lower/CCC/CCC_lower.stl") };
        Write("teeth3ds/notes/readme.stl"); // No jaw in the name: ignored.

        var library = ShowcaseScanLibrary.Open(root);
        Assert.NotNull(library);

        await using (var seed = host.Services.CreateAsyncScope())
        {
            await DemoSeed.ApplyAsync(seed.ServiceProvider, PmsTestHost.Password, CancellationToken.None);
        }

        await using (var scope = host.Services.CreateAsyncScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
            await ProductionShowcaseSeed.ApplyAsync(database, DateTimeOffset.UtcNow, CancellationToken.None, library);
        }

        await using var check = host.Services.CreateAsyncScope();
        var scans = await check.ServiceProvider.GetRequiredService<PmsDbContext>().PatientScans.AsNoTracking()
            .Where(item => item.FileName.Contains("-upper.") || item.FileName.Contains("-lower.")).ToListAsync();
        Assert.True(scans.Count >= 20);

        // The sixth showcase case is the failed crown on tooth 19, a lower tooth.
        var crown = scans.Single(item => item.Id == DemoSeed.DemoId(42, 6));
        Assert.Equal("lower", crown.Arch);
        Assert.Contains(lowers, path => File.ReadAllBytes(path).SequenceEqual(ScanStorage.Unpack(crown.Content, crown.Compressed)));
        Assert.EndsWith("-lower.stl", crown.FileName);
        Assert.Equal(ScanStorage.Unpack(crown.Content, crown.Compressed).LongLength, crown.SizeBytes);

        var uppers = scans.Where(item => item.Arch == "upper").ToList();
        Assert.NotEmpty(uppers);
        Assert.All(uppers, item => Assert.Equal(File.ReadAllBytes(upper), ScanStorage.Unpack(item.Content, item.Compressed)));
        Assert.All(uppers, item => Assert.Equal([3, 3, 0], item.ToothMap!));
        Assert.Null(crown.ToothMap);

        using var provider = await host.SignInAsAsync("provider");
        var map = await provider.GetByteArrayAsync($"/api/v1/scans/{uppers[0].Id}/teeth");
        Assert.Equal([3, 3, 0], map);
        using var missing = await provider.GetAsync($"/api/v1/scans/{crown.Id}/teeth");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        var listed = await provider.GetFromJsonAsync<JsonElement>($"/api/v1/patients/{uppers[0].PatientId}/scans");
        Assert.True(listed.EnumerateArray().Single(row => row.GetProperty("id").GetGuid() == uppers[0].Id)
            .GetProperty("hasToothMap").GetBoolean());
    }

    [Theory]
    [InlineData(18, 1)]
    [InlineData(11, 8)]
    [InlineData(21, 9)]
    [InlineData(26, 14)]
    [InlineData(36, 19)]
    [InlineData(31, 24)]
    [InlineData(41, 25)]
    [InlineData(48, 32)]
    [InlineData(55, 101)]
    [InlineData(61, 106)]
    [InlineData(75, 111)]
    [InlineData(85, 120)]
    [InlineData(56, 0)]
    [InlineData(0, 0)]
    [InlineData(19, 0)]
    public void Universal_ConvertsFdiNumbers(int fdi, int universal) =>
        Assert.Equal((byte)universal, ShowcaseScanLibrary.Universal(fdi));

    [Fact]
    public void ToothMap_IsNullWhenTheLabelsDoNotFitTheMesh()
    {
        var path = WriteLabelledObj("bad/X_upper.obj");
        File.WriteAllText(Path.ChangeExtension(path, ".json"), "{\"labels\": [16, 16]}");
        Assert.Null(ShowcaseScanLibrary.ToothMap(path, File.ReadAllBytes(path)));
        File.Delete(Path.ChangeExtension(path, ".json"));
        Assert.Null(ShowcaseScanLibrary.ToothMap(path, File.ReadAllBytes(path)));
    }

    [Fact]
    public void Open_ReturnsNullWithoutScans()
    {
        Assert.Null(ShowcaseScanLibrary.Open(null));
        Assert.Null(ShowcaseScanLibrary.Open(Path.Combine(root, "missing")));
        Assert.Null(ShowcaseScanLibrary.Open(root));
    }

    [Theory]
    [InlineData(3, 1, "upper")]
    [InlineData(19, 1, "lower")]
    [InlineData(null, 2, "upper")]
    [InlineData(null, 3, "lower")]
    public void ArchFor_FollowsTheTooth(int? tooth, int number, string arch) =>
        Assert.Equal(arch, ShowcaseScanLibrary.ArchFor(tooth, number));

    public void Dispose() => Directory.Delete(root, recursive: true);

    /// <summary>
    /// Five vertices: a quad split into two triangles on FDI 16 (Universal 3), and a triangle that is mostly gum.
    /// </summary>
    private string WriteLabelledObj(string relative)
    {
        var path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "# synthetic\nv 0 0 0\nv 1 0 0\nv 1 1 0\nv 0 1 0\nv 2 2 0\nf 1 2 3 4\nf 3/1/1 4/1/1 5/1/1\n", Encoding.ASCII);
        File.WriteAllText(Path.ChangeExtension(path, ".json"), "{\"jaw\": \"upper\", \"labels\": [16, 16, 16, 0, 0]}");
        return path;
    }

    private string Write(string relative)
    {
        var path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var name = Path.GetFileNameWithoutExtension(path);
        File.WriteAllText(path, $"solid {name}\nfacet normal 0 0 1\nouter loop\nvertex 0 0 0\nvertex 1 0 0\nvertex 0 1 0\nendloop\nendfacet\nendsolid {name}\n", Encoding.ASCII);
        return path;
    }
}
