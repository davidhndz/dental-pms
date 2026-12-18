using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DentalPMS.Api.Features.Manufacturing;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DentalPMS.Tests;

public sealed class PrinterRemovalTests(PmsTestHost host) : IClassFixture<PmsTestHost>
{
    private const string Production = "/api/v1/production";

    [Fact]
    public async Task RemovingAPrinter_NeedsTheAdministratorsPassword_AndAnUnusedPrinterIsDeleted()
    {
        await SeedAsync();
        using var admin = await host.SignInAsAsync("admin");
        using var desk = await host.SignInAsAsync("frontdesk");
        var printer = await CreatePrinterAsync(admin, "Unused test printer");

        using var denied = await PmsTestHost.SendVerifiedAsync(desk, HttpMethod.Post, $"{Production}/printers/{printer}/remove",
            new { password = PmsTestHost.Password });
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);

        using var wrong = await PmsTestHost.SendVerifiedAsync(admin, HttpMethod.Post, $"{Production}/printers/{printer}/remove",
            new { password = "not the password" });
        Assert.Equal(HttpStatusCode.Forbidden, wrong.StatusCode);
        Assert.Equal("PASSWORD_INCORRECT", (await wrong.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        Assert.Contains(await PrinterIdsAsync(admin), id => id == printer);

        using var removed = await PmsTestHost.SendVerifiedAsync(admin, HttpMethod.Post, $"{Production}/printers/{printer}/remove",
            new { password = PmsTestHost.Password });
        Assert.Equal(HttpStatusCode.OK, removed.StatusCode);
        Assert.False((await removed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("keptHistory").GetBoolean());
        Assert.DoesNotContain(await PrinterIdsAsync(admin), id => id == printer);
    }

    [Fact]
    public async Task RemovingAPrinter_IsRefusedWhileWorkIsScheduled_AndKeepsHistoryOnceItIsFinished()
    {
        await SeedAsync();
        using var admin = await host.SignInAsAsync("admin");
        var printer = await CreatePrinterAsync(admin, "Printer with work");
        var job = await AddJobAsync(printer, 2, PrintJobStatus.Scheduled);

        using var blocked = await PmsTestHost.SendVerifiedAsync(admin, HttpMethod.Post, $"{Production}/printers/{printer}/remove",
            new { password = PmsTestHost.Password });
        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
        Assert.Contains("scheduled or running", (await blocked.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("title").GetString());
        Assert.Contains(await PrinterIdsAsync(admin), id => id == printer);

        await using (var scope = host.Services.CreateAsyncScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
            (await database.PrintJobs.FindAsync(job))!.Status = PrintJobStatus.Cancelled;
            await database.SaveChangesAsync();
        }

        using var removed = await PmsTestHost.SendVerifiedAsync(admin, HttpMethod.Post, $"{Production}/printers/{printer}/remove",
            new { password = PmsTestHost.Password });
        Assert.Equal(HttpStatusCode.OK, removed.StatusCode);
        Assert.True((await removed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("keptHistory").GetBoolean());
        Assert.DoesNotContain(await PrinterIdsAsync(admin), id => id == printer);
        await using var check = host.Services.CreateAsyncScope();
        Assert.NotNull(await check.ServiceProvider.GetRequiredService<PmsDbContext>().Printers.FindAsync(printer));
    }

    private async Task SeedAsync()
    {
        await using var scope = host.Services.CreateAsyncScope();
        await DemoSeed.ApplyAsync(scope.ServiceProvider, PmsTestHost.Password, CancellationToken.None);
    }

    private static async Task<Guid> CreatePrinterAsync(HttpClient client, string name)
    {
        using var response = await PmsTestHost.SendVerifiedAsync(client, HttpMethod.Post, $"{Production}/printers",
            new { name, active = true, tags = new[] { "demo-model" } });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private static async Task<List<Guid>> PrinterIdsAsync(HttpClient client)
    {
        var setup = await client.GetFromJsonAsync<JsonElement>($"{Production}/setup");
        return setup.GetProperty("printers").EnumerateArray().Select(item => item.GetProperty("id").GetGuid()).ToList();
    }

    private async Task<Guid> AddJobAsync(Guid printer, int attempt, PrintJobStatus status)
    {
        await using var scope = host.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<PmsDbContext>();
        var job = new PrintJob
        {
            Id = Guid.NewGuid(),
            FabricationRequirementId = DemoSeed.DemoId(27, 1),
            AttemptNumber = attempt,
            Status = status,
            PrinterId = printer,
            SetupMinutes = 10,
            PrintMinutes = 45,
            UnloadMinutes = 5,
            PostProcessMinutes = 20
        };
        job.Initialize(null, DateTimeOffset.UtcNow);
        database.PrintJobs.Add(job);
        await database.SaveChangesAsync();
        return job.Id;
    }
}
