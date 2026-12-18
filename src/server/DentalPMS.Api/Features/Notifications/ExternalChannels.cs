using System.Net.Http.Json;

namespace DentalPMS.Api.Features.Notifications;

/// <summary>
/// Optional push to a phone through ntfy. It carries only the notice's external text, which never has a patient
/// name or id. ntfy topics are public, so use a long random one.
/// </summary>
internal sealed class NtfyChannel(HttpClient http, string server, string topic) : INotificationChannel
{
    public async Task SendAsync(Notice notice, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{server.TrimEnd('/')}/{Uri.EscapeDataString(topic)}")
        {
            Content = new StringContent(notice.External)
        };
        request.Headers.Add("Title", notice.Title);
        request.Headers.Add("Tags", notice.Kind is "PrintFailed" or "ResinEmpty" ? "warning" : "tooth");
        if (notice.Kind == "PrintFailed") request.Headers.Add("Priority", "high");
        using var response = await http.SendAsync(request, token);
        response.EnsureSuccessStatusCode();
    }
}

/// <summary>Optional email through Resend, to one configured address. Same rule: external text only.</summary>
internal sealed class ResendChannel(HttpClient http, string apiKey, string from, string to) : INotificationChannel
{
    public async Task SendAsync(Notice notice, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.resend.com/emails")
        {
            Content = JsonContent.Create(new { from, to = new[] { to }, subject = notice.Title, text = notice.External })
        };
        request.Headers.Authorization = new("Bearer", apiKey);
        using var response = await http.SendAsync(request, token);
        response.EnsureSuccessStatusCode();
    }
}

internal static class NotificationChannels
{
    /// <summary>Registers only the channels the operator configured. With nothing configured, nothing leaves the app.</summary>
    internal static void AddNotificationChannels(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddHttpClient("notifications", client => client.Timeout = TimeSpan.FromSeconds(5));
        var topic = configuration["Notifications:Ntfy:Topic"];
        if (!string.IsNullOrWhiteSpace(topic))
            services.AddSingleton<INotificationChannel>(provider => new NtfyChannel(
                provider.GetRequiredService<IHttpClientFactory>().CreateClient("notifications"),
                configuration["Notifications:Ntfy:Server"] is { Length: > 0 } server ? server : "https://ntfy.sh", topic));

        var key = configuration["Notifications:Resend:ApiKey"];
        var from = configuration["Notifications:Resend:From"];
        var to = configuration["Notifications:Resend:To"];
        if (!string.IsNullOrWhiteSpace(key) && !string.IsNullOrWhiteSpace(from) && !string.IsNullOrWhiteSpace(to))
            services.AddSingleton<INotificationChannel>(provider => new ResendChannel(
                provider.GetRequiredService<IHttpClientFactory>().CreateClient("notifications"), key, from, to));
    }
}
