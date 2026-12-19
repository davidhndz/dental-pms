using DentalPMS.Api.Features.Auth;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Practice;

internal static class PracticeDirectory
{
    public static async Task<IResult> ListProvidersAsync(
        HttpContext context, PmsDbContext database, CancellationToken cancellationToken, bool includeInactive = false)
    {
        if (includeInactive && !context.User.IsInRole(StaffRoles.Administrator))
        {
            return ApiProblem.Result(context, 403, "Access denied", "ACCESS_DENIED");
        }

        var providers = await database.Providers.AsNoTracking()
            .Where(provider => includeInactive || (provider.Active && provider.Staff.Active))
            .OrderBy(provider => provider.DisplayName).Take(100)
            .Select(provider => new ProviderResponse(provider.Id, provider.StaffId, provider.Staff.ResourceId,
                provider.DisplayName, provider.Active && provider.Staff.Active, provider.Version))
            .ToListAsync(cancellationToken);
        return Results.Ok(providers);
    }

    public static async Task<IResult> CreateProviderAsync(
        ProviderRequest request, HttpContext context, PmsDbContext database, ResourceRegistry resources,
        UserManager<ApplicationUser> users, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (!FieldValues.Required(request.DisplayName, 200))
        {
            return ApiProblem.Invalid(context, "Enter a provider display name.");
        }

        await using var transaction = await database.BeginSchedulingWriteAsync(cancellationToken);
        var resourceId = await database.Staff.Where(staff => staff.Id == request.StaffId)
            .Select(staff => (Guid?)staff.ResourceId).SingleOrDefaultAsync(cancellationToken);
        if (resourceId is null)
        {
            return ApiProblem.Invalid(context, "Select an active clinical staff account.");
        }

        await resources.LockAsync(resourceId.Value, cancellationToken);
        var staff = await database.Staff.SingleAsync(member => member.Id == request.StaffId, cancellationToken);
        if (!await IsActiveClinicalStaffAsync(staff, users))
        {
            return ApiProblem.Invalid(context, "Select an active clinical staff account.");
        }

        if (await database.Providers.AnyAsync(provider => provider.StaffId == staff.Id, cancellationToken))
        {
            return ApiProblem.Result(context, 409, "That staff account already has a provider record.", "PROVIDER_EXISTS");
        }

        var provider = new Provider
        {
            Id = Guid.NewGuid(),
            StaffId = staff.Id,
            Staff = staff,
            DisplayName = request.DisplayName.Trim(),
            Active = request.Active
        };
        provider.Initialize(ApiProblem.ActorId(context), clock.GetUtcNow());
        database.Providers.Add(provider);

        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Results.Created($"/api/v1/providers/{provider.Id}", ProviderResponseFor(provider));
    }

    public static async Task<IResult> UpdateProviderAsync(
        Guid id, ProviderRequest request, HttpContext context, PmsDbContext database, ResourceRegistry resources,
        UserManager<ApplicationUser> users, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (!FieldValues.Required(request.DisplayName, 200))
        {
            return ApiProblem.Invalid(context, "Enter a provider display name.");
        }

        await using var transaction = await database.BeginSchedulingWriteAsync(cancellationToken);
        var resourceId = await database.Providers.Where(provider => provider.Id == id)
            .Select(provider => (Guid?)provider.Staff.ResourceId).SingleOrDefaultAsync(cancellationToken);
        if (resourceId is null)
        {
            return Results.NotFound();
        }

        await resources.LockAsync(resourceId.Value, cancellationToken);
        var provider = await database.Providers.Include(item => item.Staff).SingleAsync(item => item.Id == id, cancellationToken);
        if (request.ExpectedVersion != provider.Version)
        {
            return ApiProblem.Stale(context);
        }

        if (request.StaffId != provider.StaffId || (request.Active && !await IsActiveClinicalStaffAsync(provider.Staff, users)))
        {
            return ApiProblem.Invalid(context, "An active provider must retain its active clinical staff account.");
        }

        var now = clock.GetUtcNow();
        if (!request.Active && await BookingConfiguration.UpcomingFor(database, resourceId.Value, now).AnyAsync(cancellationToken))
        {
            return BookingConfiguration.HasBookings(context);
        }

        provider.DisplayName = request.DisplayName.Trim();
        provider.Active = request.Active;
        provider.MarkChanged(ApiProblem.ActorId(context), now);
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Results.Ok(ProviderResponseFor(provider));
    }

    public static async Task<IResult> ListOperatoriesAsync(PmsDbContext database, CancellationToken cancellationToken)
    {
        return Results.Ok(await database.Operatories.AsNoTracking().OrderBy(room => room.Name).Take(100)
            .Select(room => new OperatoryResponse(room.Id, room.ResourceId, room.Name, room.Active, room.Version))
            .ToListAsync(cancellationToken));
    }

    public static async Task<IResult> CreateOperatoryAsync(
        OperatoryRequest request, HttpContext context, PmsDbContext database, ResourceRegistry resources,
        TimeProvider clock, CancellationToken cancellationToken)
    {
        if (!FieldValues.Required(request.Name, 200))
        {
            return ApiProblem.Invalid(context, "Enter an operatory name.");
        }

        var resource = resources.Create("Operatory", request.Active);
        var room = new Operatory
        {
            Id = Guid.NewGuid(),
            ResourceId = resource.Id,
            Resource = resource,
            Name = request.Name.Trim(),
            Active = request.Active
        };
        room.Initialize(ApiProblem.ActorId(context), clock.GetUtcNow());
        database.Operatories.Add(room);
        await database.SaveChangesAsync(cancellationToken);
        return Results.Created($"/api/v1/operatories/{room.Id}", OperatoryResponseFor(room));
    }

    public static async Task<IResult> UpdateOperatoryAsync(
        Guid id, OperatoryRequest request, HttpContext context, PmsDbContext database, ResourceRegistry resources,
        TimeProvider clock, CancellationToken cancellationToken)
    {
        if (!FieldValues.Required(request.Name, 200))
        {
            return ApiProblem.Invalid(context, "Enter an operatory name.");
        }

        await using var transaction = await database.BeginSchedulingWriteAsync(cancellationToken);
        var resourceId = await database.Operatories.Where(room => room.Id == id)
            .Select(room => (Guid?)room.ResourceId).SingleOrDefaultAsync(cancellationToken);
        if (resourceId is null)
        {
            return Results.NotFound();
        }

        await resources.LockAsync(resourceId.Value, cancellationToken);
        var room = await database.Operatories.Include(item => item.Resource).SingleAsync(item => item.Id == id, cancellationToken);
        if (request.ExpectedVersion != room.Version)
        {
            return ApiProblem.Stale(context);
        }

        var now = clock.GetUtcNow();
        if (!request.Active && await BookingConfiguration.UpcomingFor(database, room.ResourceId, now).AnyAsync(cancellationToken))
        {
            return BookingConfiguration.HasBookings(context);
        }

        room.Name = request.Name.Trim();
        room.Active = request.Active;
        room.Resource.Active = request.Active;
        room.MarkChanged(ApiProblem.ActorId(context), now);
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Results.Ok(OperatoryResponseFor(room));
    }

    public static async Task<IResult> ListAppointmentTypesAsync(PmsDbContext database, CancellationToken cancellationToken)
    {
        return Results.Ok(await database.AppointmentTypes.AsNoTracking().OrderBy(type => type.Name).Take(100)
            .Select(type => new AppointmentTypeResponse(type.Id, type.Name, type.DefaultDurationMinutes, type.Active, type.Version, type.Color))
            .ToListAsync(cancellationToken));
    }

    public static Task<IResult> CreateAppointmentTypeAsync(
        AppointmentTypeRequest request, HttpContext context, PmsDbContext database,
        TimeProvider clock, CancellationToken cancellationToken)
    {
        return SaveAppointmentTypeAsync(null, request, context, database, clock, cancellationToken);
    }

    public static Task<IResult> UpdateAppointmentTypeAsync(
        Guid id, AppointmentTypeRequest request, HttpContext context, PmsDbContext database,
        TimeProvider clock, CancellationToken cancellationToken)
    {
        return SaveAppointmentTypeAsync(id, request, context, database, clock, cancellationToken);
    }

    private static async Task<IResult> SaveAppointmentTypeAsync(
        Guid? id, AppointmentTypeRequest request, HttpContext context, PmsDbContext database,
        TimeProvider clock, CancellationToken cancellationToken)
    {
        if (!FieldValues.Required(request.Name, 200) || request.DefaultDurationMinutes is < 1 or > 1440)
        {
            return ApiProblem.Invalid(context, "Enter an appointment type name and a duration between 1 and 1,440 minutes.");
        }

        if (request.Color is { Length: > 0 } color && !System.Text.RegularExpressions.Regex.IsMatch(color, "^#[0-9a-fA-F]{6}$"))
        {
            return ApiProblem.Invalid(context, "Choose a colour as #rrggbb.");
        }

        var actorId = ApiProblem.ActorId(context);
        var now = clock.GetUtcNow();
        var type = id is null
            ? new AppointmentType { Id = Guid.NewGuid(), Name = request.Name.Trim() }
            : await database.AppointmentTypes.FindAsync([id.Value], cancellationToken);
        if (type is null)
        {
            return Results.NotFound();
        }

        if (id is null)
        {
            type.Initialize(actorId, now);
            database.AppointmentTypes.Add(type);
        }
        else if (request.ExpectedVersion != type.Version)
        {
            return ApiProblem.Stale(context);
        }
        else
        {
            type.MarkChanged(actorId, now);
        }

        type.Name = request.Name.Trim();
        type.DefaultDurationMinutes = request.DefaultDurationMinutes;
        type.Active = request.Active;
        type.Color = string.IsNullOrEmpty(request.Color) ? null : request.Color.ToLowerInvariant();
        await database.SaveChangesAsync(cancellationToken);
        var response = new AppointmentTypeResponse(type.Id, type.Name, type.DefaultDurationMinutes, type.Active, type.Version, type.Color);
        return id is null ? Results.Created($"/api/v1/appointment-types/{type.Id}", response) : Results.Ok(response);
    }

    private static async Task<bool> IsActiveClinicalStaffAsync(StaffMember staff, UserManager<ApplicationUser> users)
    {
        var user = staff.Active ? await users.FindByIdAsync(staff.IdentityUserId.ToString()) : null;
        if (user is null) return false;
        foreach (var role in StaffRoles.Treating)
            if (await users.IsInRoleAsync(user, role)) return true;
        return false;
    }

    private static ProviderResponse ProviderResponseFor(Provider provider)
    {
        return new ProviderResponse(provider.Id, provider.StaffId, provider.Staff.ResourceId,
            provider.DisplayName, provider.Active && provider.Staff.Active, provider.Version);
    }

    private static OperatoryResponse OperatoryResponseFor(Operatory room)
    {
        return new OperatoryResponse(room.Id, room.ResourceId, room.Name, room.Active, room.Version);
    }
}
