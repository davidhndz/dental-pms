using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Xunit;

namespace DentalPMS.Tests;

public sealed class BadRequestTests(PmsTestHost host) : IClassFixture<PmsTestHost>
{
    [Fact]
    public async Task UnreadableBodies_AreValidationErrors_NotServerErrors()
    {
        using var provider = await host.SignInAsAsync("provider");
        var path = $"/api/v1/patients/{Guid.Parse("da100000-0000-4000-8007-000000000009")}/findings";

        using (var unknownChoice = await PmsTestHost.SendVerifiedAsync(provider, HttpMethod.Post, path,
                   new { toothNumber = 19, surfaces = new[] { "O" } }))
            await AssertValidationAsync(unknownChoice);

        using var csrf = JsonDocument.Parse(await provider.GetStringAsync("/api/v1/auth/csrf"));
        using var broken = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent("{\"toothNumber\": 19,", Encoding.UTF8, "application/json")
        };
        broken.Headers.Add("X-CSRF-TOKEN", csrf.RootElement.GetProperty("token").GetString());
        using var response = await provider.SendAsync(broken);
        await AssertValidationAsync(response);
    }

    private static async Task AssertValidationAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("VALIDATION_ERROR", problem.GetProperty("code").GetString());
        Assert.Equal("The request couldn't be read.", problem.GetProperty("title").GetString());
    }
}
