using DentalPMS.Api.Features.Auth;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Infrastructure.Persistence;

public static class DemoSeed
{
    private static readonly DemoAccount[] Accounts =
    [
        new("admin", "Riley Chen", StaffRoles.Administrator, 1),
        new("frontdesk", "Jamie Ortiz", StaffRoles.FrontDesk, 2),
        new("provider", "Dr. Morgan Ellis", StaffRoles.ClinicalProvider, 3),
        new("provider2", "Dr. Avery Hart", StaffRoles.ClinicalProvider, 4),
        new("hygienist", "Sam Patel", StaffRoles.Hygienist, 10),
        new("assistant", "Taylor Brooks", StaffRoles.Assistant, 11),
        new("manager", "Casey Nguyen", StaffRoles.OfficeManager, 12),
        new("billing", "Drew Kim", StaffRoles.Billing, 13)
    ];

    /// <summary>
    /// True for the accounts every reviewer of the live demo shares. With Demo:SharedAccounts on, their sign-in can't be
    /// changed (password, username, role, active, two-step sign-in), so one visitor can't lock the others out.
    /// </summary>
    public static bool IsShared(IConfiguration configuration, string? userName) =>
        configuration.GetValue<bool>("Demo:SharedAccounts") && Accounts.Any(account => account.Username == userName);

    public static async Task ApplyAsync(
        IServiceProvider services, string password, CancellationToken cancellationToken, bool seedSchedule = true)
    {
        var database = services.GetRequiredService<PmsDbContext>();
        var users = services.GetRequiredService<UserManager<ApplicationUser>>();
        var roles = services.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        var clock = services.GetRequiredService<TimeProvider>();

        await using var transaction = await database.BeginSchedulingWriteAsync(cancellationToken);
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
            var staff = new StaffMember
            {
                Id = staffId,
                IdentityUserId = user.Id,
                ResourceId = resource.Id,
                Name = account.Name
            };
            staff.Initialize(null, clock.GetUtcNow());
            database.Staff.Add(staff);
            await database.SaveChangesAsync(cancellationToken);
        }

        await PracticeDemoSeed.ApplyAsync(database, clock, cancellationToken);
        await RecallDemoSeed.ApplyTypesAsync(database, clock.GetUtcNow(), cancellationToken);
        await NoteTemplateDemoSeed.ApplyAsync(database, clock.GetUtcNow(), cancellationToken);
        if (seedSchedule)
        {
            await SchedulingDemoSeed.ApplyAsync(database, clock.GetUtcNow(), cancellationToken);
            await WorkflowDemoSeed.ApplyAsync(database, clock.GetUtcNow(), cancellationToken);
            await ProductionDemoSeed.ApplyAsync(database, clock.GetUtcNow(), cancellationToken);
            await ApplianceDemoSeed.ApplyAsync(database, clock.GetUtcNow(), cancellationToken);
            var configuration = services.GetRequiredService<IConfiguration>();
            if (configuration.GetValue<bool>("Demo:ProductionShowcase"))
            {
                var library = ShowcaseScanLibrary.Open(configuration["Demo:ScanLibrary"]);
                await ProductionShowcaseSeed.ApplyAsync(database, clock.GetUtcNow(), cancellationToken, library);
            }

            // Before insurance and X-rays, so the demo patient gets both like everyone else.
            await JourneyDemoSeed.ApplyAsync(database, clock.GetUtcNow(), cancellationToken);
            // After the story seeds, so it only fills times they left open.
            await PracticeDayDemoSeed.ApplyAsync(database, clock.GetUtcNow(), cancellationToken);
            await MaterialsDemoSeed.ApplyAsync(database, clock.GetUtcNow(), cancellationToken);
            await InsuranceDemoSeed.ApplyAsync(database, clock.GetUtcNow(), cancellationToken);
            await AccountDemoSeed.ApplyAsync(database, clock.GetUtcNow(), cancellationToken);
            await PerioDemoSeed.ApplyAsync(database, clock.GetUtcNow(), cancellationToken);
            await LabDemoSeed.ApplyAsync(database, clock.GetUtcNow(), cancellationToken);
            await ChartDemoSeed.ApplyAsync(database, clock.GetUtcNow(), cancellationToken);
            await XrayDemoSeed.ApplyAsync(database, clock.GetUtcNow(), configuration["Demo:ScanLibrary"], cancellationToken);
            await Features.ScanInbox.ScanInboxDemo.SeedAsync(database, clock.GetUtcNow(), configuration["Demo:ScanLibrary"], cancellationToken);
            await RecallDemoSeed.ApplyPatientsAsync(database, clock.GetUtcNow(), cancellationToken);
            await MessagingDemoSeed.ApplyAsync(database, clock.GetUtcNow(), cancellationToken);
            await ClaimsDemoSeed.ApplyAsync(services, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    internal static Guid DemoId(int group, int number)
    {
        return Guid.Parse($"da100000-0000-4000-8{group:x3}-{number:D12}");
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
