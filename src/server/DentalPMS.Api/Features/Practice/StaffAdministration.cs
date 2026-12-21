using DentalPMS.Api.Features.Auth;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Practice;

internal static class StaffAdministration
{
    public static async Task<IResult> ListAsync(PmsDbContext database, CancellationToken cancellationToken)
    {
        var staff = await (
            from member in database.Staff.AsNoTracking()
            join user in database.Users on member.IdentityUserId equals user.Id
            orderby member.Name
            select new StaffResponse(member.Id, member.Name, user.UserName ?? "",
                (from membership in database.UserRoles
                 join role in database.Roles on membership.RoleId equals role.Id
                 where membership.UserId == user.Id
                 orderby role.Name
                 select role.Name).FirstOrDefault() ?? "", member.Active, member.Version))
            .Take(100).ToListAsync(cancellationToken);
        return Results.Ok(staff);
    }

    public static Task<IResult> CreateAsync(
        StaffRequest request, HttpContext context, PmsDbContext database, ResourceRegistry resources,
        UserManager<ApplicationUser> users, TimeProvider clock, CancellationToken cancellationToken)
    {
        return SaveAsync(null, request, context, database, resources, users, clock, cancellationToken);
    }

    public static Task<IResult> UpdateAsync(
        Guid id, StaffRequest request, HttpContext context, PmsDbContext database, ResourceRegistry resources,
        UserManager<ApplicationUser> users, TimeProvider clock, CancellationToken cancellationToken)
    {
        return SaveAsync(id, request, context, database, resources, users, clock, cancellationToken);
    }

    private static async Task<IResult> SaveAsync(
        Guid? id, StaffRequest request, HttpContext context, PmsDbContext database, ResourceRegistry resources,
        UserManager<ApplicationUser> users, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (!FieldValues.Required(request.Name, 200) || !FieldValues.Required(request.Username, 256) ||
            !StaffRoles.All.Contains(request.Role) ||
            (id is null && string.IsNullOrEmpty(request.Password)) || request.Password is { Length: > 256 })
        {
            return ApiProblem.Invalid(context, "Enter a valid name, username, role and initial password for a new account.");
        }

        var actor = ApiProblem.ActorId(context);
        var now = clock.GetUtcNow();
        await using var transaction = await database.BeginSchedulingWriteAsync(cancellationToken);
        StaffMember staff;
        SchedulableResource resource;
        ApplicationUser user;
        if (id is null)
        {
            user = new ApplicationUser { Id = Guid.NewGuid(), UserName = request.Username.Trim() };
            var created = await users.CreateAsync(user, request.Password ?? "");
            if (!created.Succeeded)
            {
                return IdentityProblem(created, context);
            }

            resource = resources.Create("Staff", request.Active);
            staff = new StaffMember
            {
                Id = Guid.NewGuid(),
                IdentityUserId = user.Id,
                ResourceId = resource.Id,
                Name = request.Name.Trim()
            };
            staff.Initialize(actor, now);
            database.Staff.Add(staff);
        }
        else
        {
            var resourceId = await database.Staff.Where(member => member.Id == id)
                .Select(member => (Guid?)member.ResourceId).SingleOrDefaultAsync(cancellationToken);
            if (resourceId is null)
            {
                return Results.NotFound();
            }

            await resources.LockAsync(resourceId.Value, cancellationToken);
            staff = await database.Staff.SingleAsync(member => member.Id == id, cancellationToken);
            if (request.ExpectedVersion != staff.Version)
            {
                return ApiProblem.Stale(context);
            }

            if (id == actor && (!request.Active || request.Role != StaffRoles.Administrator))
            {
                return ApiProblem.Invalid(context, "Your account must remain an active administrator.");
            }

            if (!request.Active && await BookingConfiguration.UpcomingFor(database, staff.ResourceId, now)
                .AnyAsync(cancellationToken))
            {
                return BookingConfiguration.HasBookings(context);
            }

            if (!StaffRoles.Treating.Contains(request.Role) &&
                await database.Providers.AnyAsync(provider => provider.StaffId == id && provider.Active, cancellationToken))
            {
                return ApiProblem.Invalid(context, "Deactivate the provider designation before changing its clinical role.");
            }

            resource = await database.Resources.SingleAsync(item => item.Id == resourceId.Value, cancellationToken);
            user = await users.FindByIdAsync(staff.IdentityUserId.ToString())
                ?? throw new InvalidOperationException("Staff identity is missing.");
            if (DemoSeed.IsShared(context.RequestServices.GetRequiredService<IConfiguration>(), user.UserName) &&
                (!string.Equals(user.UserName, request.Username.Trim(), StringComparison.Ordinal) ||
                 !string.IsNullOrEmpty(request.Password) || !request.Active ||
                 !(await users.GetRolesAsync(user)).Contains(request.Role)))
            {
                return ApiProblem.Result(context, 409,
                    "This is a shared demo account, so its username, password, role and status can't be changed here. Add a new staff member to try it.",
                    "DEMO_ACCOUNT");
            }

            if (!string.Equals(user.UserName, request.Username.Trim(), StringComparison.Ordinal))
            {
                var renamed = await users.SetUserNameAsync(user, request.Username.Trim());
                if (!renamed.Succeeded)
                {
                    return IdentityProblem(renamed, context);
                }
            }

            if (!string.IsNullOrEmpty(request.Password))
            {
                var removed = await users.RemovePasswordAsync(user);
                if (!removed.Succeeded)
                {
                    return IdentityProblem(removed, context);
                }

                var reset = await users.AddPasswordAsync(user, request.Password);
                if (!reset.Succeeded)
                {
                    return IdentityProblem(reset, context);
                }
            }

            staff.MarkChanged(actor, now);
        }

        var roles = await users.GetRolesAsync(user);
        var previousRoles = roles.Where(role => role != request.Role).ToArray();
        if (previousRoles.Length > 0)
        {
            var removed = await users.RemoveFromRolesAsync(user, previousRoles);
            if (!removed.Succeeded)
            {
                return IdentityProblem(removed, context);
            }
        }

        if (!roles.Contains(request.Role))
        {
            var assigned = await users.AddToRoleAsync(user, request.Role);
            if (!assigned.Succeeded)
            {
                return IdentityProblem(assigned, context);
            }
        }

        staff.Name = request.Name.Trim();
        staff.Active = request.Active;
        resource.Active = request.Active;
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        var response = new StaffResponse(staff.Id, staff.Name, user.UserName ?? "", request.Role, staff.Active, staff.Version);
        return id is null ? Results.Created($"/api/v1/staff/{staff.Id}", response) : Results.Ok(response);
    }

    private static IResult IdentityProblem(IdentityResult result, HttpContext context)
    {
        if (result.Errors.Any(error => error.Code == "DuplicateUserName"))
        {
            return ApiProblem.Result(context, 409, "That username is already in use.", "USERNAME_EXISTS");
        }

        return ApiProblem.Invalid(context, string.Join(" ", result.Errors.Select(error => error.Description)));
    }
}
