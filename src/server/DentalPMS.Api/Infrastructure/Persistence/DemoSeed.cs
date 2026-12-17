using DentalPMS.Api.Features.Auth;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Infrastructure.Persistence;

public static class DemoSeed
{
    private static readonly DemoAccount[] Accounts =
    [
        new("admin", "Practice Administrator", StaffRoles.Administrator, 1),
        new("frontdesk", "Front Desk", StaffRoles.FrontDesk, 2),
        new("provider", "Clinical Provider", StaffRoles.ClinicalProvider, 3)
    ];

    public static async Task ApplyAsync(IServiceProvider services, string password, CancellationToken cancellationToken)
    {
        var database = services.GetRequiredService<PmsDbContext>();
        var users = services.GetRequiredService<UserManager<ApplicationUser>>();
        var roles = services.GetRequiredService<RoleManager<IdentityRole<Guid>>>();

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        foreach (var account in Accounts)
        {
            if (!await roles.RoleExistsAsync(account.Role))
            {
                RequireSuccess(await roles.CreateAsync(new IdentityRole<Guid>(account.Role)));
            }

            var staffId = DemoId(1, account.Number);
            if (await database.Staff.AnyAsync(staff => staff.Id == staffId, cancellationToken))
            {
                continue;
            }

            var user = new ApplicationUser { Id = DemoId(2, account.Number), UserName = account.Username };
            RequireSuccess(await users.CreateAsync(user, password));
            RequireSuccess(await users.AddToRoleAsync(user, account.Role));

            var resource = new SchedulableResource { Id = DemoId(3, account.Number), Type = "Staff" };
            database.Resources.Add(resource);
            database.Staff.Add(new StaffMember
            {
                Id = staffId,
                IdentityUserId = user.Id,
                ResourceId = resource.Id,
                Name = account.Name
            });
            await database.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    private static Guid DemoId(int group, int number)
    {
        return Guid.Parse($"da100000-0000-4000-800{group}-{number:D12}");
    }

    private static void RequireSuccess(IdentityResult result)
    {
        if (!result.Succeeded)
        {
            throw new InvalidOperationException($"Demo seed failed: {string.Join(", ", result.Errors.Select(error => error.Code))}");
        }
    }

    private sealed record DemoAccount(string Username, string Name, string Role, int Number);
}
