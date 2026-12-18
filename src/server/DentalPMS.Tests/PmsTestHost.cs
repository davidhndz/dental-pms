using System.Net.Http.Json;
using System.Text.Json;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;
using Xunit;

namespace DentalPMS.Tests;

public sealed class PmsTestHost : IAsyncLifetime
{
    public const string Password = "DentalLocal!2026";
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17").Build();
    private WebApplicationFactory<Program>? _factory;

    public IServiceProvider Services => Factory.Services;

    private WebApplicationFactory<Program> Factory => _factory ?? throw new InvalidOperationException("Test host was not started.");

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Pms"] = _postgres.GetConnectionString()
                })));

        await using var scope = Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        await services.GetRequiredService<PmsDbContext>().Database.MigrateAsync();
        await DemoSeed.ApplyAsync(services, Password, CancellationToken.None, seedSchedule: false);
    }

    public async Task DisposeAsync()
    {
        if (_factory is not null)
        {
            await _factory.DisposeAsync();
        }

        await _postgres.DisposeAsync();
    }

    public HttpClient CreateClient(TimeProvider? clock = null, IDictionary<string, string?>? settings = null)
    {
        var factory = clock is null && settings is null ? Factory : Factory.WithWebHostBuilder(builder =>
        {
            if (settings is not null) builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(settings));
            if (clock is not null) builder.ConfigureServices(services => services.AddSingleton(clock));
        });
        return factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });
    }

    public async Task<HttpClient> SignInAsAsync(
        string username, TimeProvider? clock = null, IDictionary<string, string?>? settings = null)
    {
        var client = CreateClient(clock, settings);
        using var login = await SignInAsync(client, username);
        login.EnsureSuccessStatusCode();
        return client;
    }

    public static Task<HttpResponseMessage> SignInAsync(HttpClient client, string username)
    {
        return SendVerifiedAsync(client, HttpMethod.Post, "/api/v1/auth/login", new { username, password = Password });
    }

    public static async Task<HttpResponseMessage> SendVerifiedAsync(
        HttpClient client, HttpMethod method, string path, object? body = null)
    {
        using var csrf = JsonDocument.Parse(await client.GetStringAsync("/api/v1/auth/csrf"));
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Add("X-CSRF-TOKEN", csrf.RootElement.GetProperty("token").GetString());
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return await client.SendAsync(request);
    }
}
