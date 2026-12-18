using System.Net;
using DentalPMS.Api.Features.Notifications;
using Xunit;

namespace DentalPMS.Tests;

public sealed class ExternalChannelTests
{
    private sealed class Recorder : HttpMessageHandler
    {
        public List<(HttpRequestMessage Request, string Body)> Sent { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Sent.Add((request, request.Content is null ? "" : await request.Content.ReadAsStringAsync(token)));
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    private static readonly Notice Finished = new("PrintFinished", "Print finished",
        "Night guard for Pat Example is done on Pro 2.", "/production?case=1", "Night guard finished on Pro 2, ready to unload.");

    [Fact]
    public async Task Ntfy_SendsOnlyTheExternalText()
    {
        var recorder = new Recorder();
        await new NtfyChannel(new HttpClient(recorder), "https://ntfy.example.test/", "long-random-topic").SendAsync(Finished, CancellationToken.None);
        var (request, body) = Assert.Single(recorder.Sent);
        Assert.Equal("https://ntfy.example.test/long-random-topic", request.RequestUri!.ToString());
        Assert.Equal(Finished.External, body);
        Assert.DoesNotContain("Pat Example", body + string.Join("", request.Headers.SelectMany(header => header.Value)));
    }

    [Fact]
    public async Task Resend_SendsOnlyTheExternalText_ToTheConfiguredAddressWithABearerKey()
    {
        var recorder = new Recorder();
        await new ResendChannel(new HttpClient(recorder), "re_test_key", "pms@example.test", "owner@example.test")
            .SendAsync(Finished, CancellationToken.None);
        var (request, body) = Assert.Single(recorder.Sent);
        Assert.Equal("Bearer", request.Headers.Authorization!.Scheme);
        Assert.Contains("owner@example.test", body);
        Assert.Contains(Finished.External, body);
        Assert.DoesNotContain("Pat Example", body);
    }
}
