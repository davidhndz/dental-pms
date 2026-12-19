using DentalPMS.Api.Features.Claims;

namespace DentalPMS.Api.Infrastructure.Persistence;

/// <summary>Queues claims for the demo's completed insured work and checks eligibility for the coming visits.</summary>
internal static class ClaimsDemoSeed
{
    public static async Task ApplyAsync(IServiceProvider services, CancellationToken token)
    {
        var claims = services.GetRequiredService<ClaimService>();
        await claims.BuildAsync(null, token);
        await claims.CheckEligibilityAsync(3, token);
    }
}
