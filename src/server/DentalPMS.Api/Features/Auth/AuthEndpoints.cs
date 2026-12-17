using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Identity;

namespace DentalPMS.Api.Features.Auth;

public static class AuthEndpoints
{
    public static void MapStaffAuth(this RouteGroupBuilder api)
    {
        var auth = api.MapGroup("/auth").WithTags("Staff authentication");
        auth.MapGet("/csrf", GetCsrf).AllowAnonymous();
        auth.MapPost("/login", LoginAsync).AllowAnonymous().Produces<StaffSession>();
        auth.MapGet("/me", GetCurrentSessionAsync).Produces<StaffSession>();
        auth.MapPost("/logout", LogoutAsync);
    }

    private static IResult GetCsrf(HttpContext context, IAntiforgery antiforgery)
    {
        context.Response.Headers.CacheControl = "no-store";
        return Results.Ok(new { token = antiforgery.GetAndStoreTokens(context).RequestToken });
    }

    private static async Task<IResult> LoginAsync(
        LoginRequest request,
        HttpContext context,
        UserManager<ApplicationUser> users,
        SignInManager<ApplicationUser> signIn,
        StaffSessionService staffSessions,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Username) || request.Username.Length > 256 ||
            string.IsNullOrEmpty(request.Password) || request.Password.Length > 256)
        {
            return Problem(context, 400, "Enter a valid username and password", "VALIDATION_ERROR");
        }

        var user = await users.FindByNameAsync(request.Username.Trim());
        if (user is null)
        {
            return InvalidCredentials(context);
        }

        var passwordCheck = await signIn.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true);
        if (!passwordCheck.Succeeded)
        {
            return InvalidCredentials(context);
        }

        var session = await staffSessions.GetSessionAsync(user, cancellationToken);
        if (session is null)
        {
            return InvalidCredentials(context);
        }

        await signIn.SignInAsync(user, isPersistent: false);
        context.Response.Headers.CacheControl = "no-store";
        return Results.Ok(session);
    }

    private static async Task<IResult> GetCurrentSessionAsync(
        HttpContext context,
        UserManager<ApplicationUser> users,
        StaffSessionService staffSessions,
        CancellationToken cancellationToken)
    {
        var user = await users.GetUserAsync(context.User);
        var session = user is null ? null : await staffSessions.GetSessionAsync(user, cancellationToken);
        context.Response.Headers.CacheControl = "no-store";
        return session is null
            ? Problem(context, 401, "Sign-in required", "AUTH_REQUIRED")
            : Results.Ok(session);
    }

    private static async Task<IResult> LogoutAsync(SignInManager<ApplicationUser> signIn)
    {
        await signIn.SignOutAsync();
        return Results.NoContent();
    }

    private static IResult InvalidCredentials(HttpContext context)
    {
        return Problem(context, 401, "The username or password was not accepted.", "INVALID_CREDENTIALS");
    }

    internal static IResult Problem(HttpContext context, int status, string title, string code)
    {
        return Results.Problem(
            title: title,
            statusCode: status,
            extensions: new Dictionary<string, object?>
            {
                ["code"] = code,
                ["traceId"] = context.TraceIdentifier
            });
    }

    private sealed record LoginRequest(string Username, string Password);
}
