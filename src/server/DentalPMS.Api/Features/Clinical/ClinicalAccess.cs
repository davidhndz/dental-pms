using DentalPMS.Api.Features.Auth;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Clinical;

internal static class ClinicalAccess
{
    public static Task<Guid?> ProviderIdAsync(HttpContext context, PmsDbContext database, CancellationToken cancellationToken)
    {
        if (!context.User.IsInRole(StaffRoles.ClinicalProvider))
        {
            return Task.FromResult<Guid?>(null);
        }

        var actor = ApiProblem.ActorId(context);
        return database.Providers.Where(provider => provider.StaffId == actor && provider.Active && provider.Staff.Active)
            .Select(provider => (Guid?)provider.Id).SingleOrDefaultAsync(cancellationToken);
    }
}
