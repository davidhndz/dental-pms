using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Auth;

public sealed class StaffSessionService(PmsDbContext database, UserManager<ApplicationUser> users)
{
    public Task<StaffMember?> FindActiveStaffAsync(Guid userId, CancellationToken cancellationToken)
    {
        return database.Staff.AsNoTracking().SingleOrDefaultAsync(
            staff => staff.IdentityUserId == userId && staff.Active,
            cancellationToken);
    }

    public async Task<StaffSession?> GetSessionAsync(ApplicationUser user, CancellationToken cancellationToken)
    {
        var staff = await FindActiveStaffAsync(user.Id, cancellationToken);
        if (staff is null)
        {
            return null;
        }

        var roles = await users.GetRolesAsync(user);
        // The practice's time zone, so every screen shows times as the practice keeps them, wherever the browser is.
        var timezone = await database.Practice.AsNoTracking().Select(practice => practice.Timezone).FirstOrDefaultAsync(cancellationToken);
        return new StaffSession(staff.Id, staff.Name, roles.Order(StringComparer.Ordinal).ToArray(), Permissions.For(roles),
            user.TwoFactorEnabled, timezone);
    }
}
