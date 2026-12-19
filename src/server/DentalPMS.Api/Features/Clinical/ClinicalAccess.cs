using DentalPMS.Api.Features.Auth;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Clinical;

internal static class ClinicalAccess
{
    /// <summary>Reading clinical records needs only the permission; writing needs a provider designation.</summary>
    public static bool CanRead(HttpContext context) =>
        Permissions.Matrix.Single(item => item.Name == Permissions.ClinicalRecords).Roles.Any(context.User.IsInRole);

    public static Task<Guid?> ProviderIdAsync(HttpContext context, PmsDbContext database, CancellationToken cancellationToken)
    {
        if (!StaffRoles.IsTreating(context.User))
        {
            return Task.FromResult<Guid?>(null);
        }

        var actor = ApiProblem.ActorId(context);
        return database.Providers.Where(provider => provider.StaffId == actor && provider.Active && provider.Staff.Active)
            .Select(provider => (Guid?)provider.Id).SingleOrDefaultAsync(cancellationToken);
    }
}
