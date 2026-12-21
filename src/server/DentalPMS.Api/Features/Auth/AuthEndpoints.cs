using DentalPMS.Api.Infrastructure.Persistence;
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
        auth.MapGet("/mfa", MfaStatusAsync);
        auth.MapPost("/mfa/setup", MfaSetupAsync);
        auth.MapPost("/mfa/enable", MfaEnableAsync);
        auth.MapPost("/mfa/disable", MfaDisableAsync);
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

        // The live demo's shared logins never lock: one visitor's typos must not shut every other reviewer out.
        var shared = DemoSeed.IsShared(context.RequestServices.GetRequiredService<IConfiguration>(), user.UserName);
        var passwordCheck = await signIn.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: !shared);
        if (passwordCheck.IsLockedOut && !shared)
        {
            return Problem(context, 429, "Too many tries. Wait 15 minutes, then try again.", "LOCKED_OUT");
        }

        if (!passwordCheck.Succeeded)
        {
            return InvalidCredentials(context);
        }

        // With an authenticator app turned on, the password alone is not enough: the six-digit code (or one of the
        // recovery codes) must come with it. The client asks for it after this first answer.
        if (user.TwoFactorEnabled)
        {
            if (string.IsNullOrWhiteSpace(request.Code))
            {
                return Problem(context, 401, "Enter the code from your authenticator app.", "MFA_REQUIRED");
            }

            if (!await CodeAcceptedAsync(users, user, request.Code, allowRecovery: true))
            {
                await users.AccessFailedAsync(user);
                return Problem(context, 401, "That code was not accepted. Try the current code.", "MFA_INVALID");
            }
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

    private static async Task<IResult> MfaStatusAsync(HttpContext context, UserManager<ApplicationUser> users)
    {
        var user = await users.GetUserAsync(context.User);
        if (user is null) return Problem(context, 401, "Sign-in required", "AUTH_REQUIRED");
        return Results.Ok(new { enabled = user.TwoFactorEnabled, recoveryCodesLeft = await users.CountRecoveryCodesAsync(user) });
    }

    /// <summary>Creates a new secret for the authenticator app. It only takes effect once a code from it is confirmed.</summary>
    private static async Task<IResult> MfaSetupAsync(HttpContext context, UserManager<ApplicationUser> users,
        SignInManager<ApplicationUser> signIn)
    {
        var user = await users.GetUserAsync(context.User);
        if (user is null) return Problem(context, 401, "Sign-in required", "AUTH_REQUIRED");
        if (DemoSeed.IsShared(context.RequestServices.GetRequiredService<IConfiguration>(), user.UserName))
            return Problem(context, 409, "Two-step sign-in is off for the shared demo accounts, so other visitors can still sign in.", "DEMO_ACCOUNT");
        if (user.TwoFactorEnabled) return Problem(context, 409, "The authenticator app is already on. Turn it off first.", "MFA_ALREADY_ON");
        await users.ResetAuthenticatorKeyAsync(user);
        // Changing the key changes the account's security stamp; renew this sign-in so the person stays signed in.
        await signIn.RefreshSignInAsync(user);
        var key = await users.GetAuthenticatorKeyAsync(user) ?? "";
        var label = Uri.EscapeDataString($"Dental PMS:{user.UserName}");
        context.Response.Headers.CacheControl = "no-store";
        return Results.Ok(new { key, uri = $"otpauth://totp/{label}?secret={key}&issuer=Dental%20PMS&digits=6" });
    }

    private static async Task<IResult> MfaEnableAsync(MfaCodeRequest request, HttpContext context, UserManager<ApplicationUser> users,
        SignInManager<ApplicationUser> signIn)
    {
        var user = await users.GetUserAsync(context.User);
        if (user is null) return Problem(context, 401, "Sign-in required", "AUTH_REQUIRED");
        if (DemoSeed.IsShared(context.RequestServices.GetRequiredService<IConfiguration>(), user.UserName))
            return Problem(context, 409, "Two-step sign-in is off for the shared demo accounts, so other visitors can still sign in.", "DEMO_ACCOUNT");
        if (user.TwoFactorEnabled) return Problem(context, 409, "The authenticator app is already on.", "MFA_ALREADY_ON");
        if (await users.GetAuthenticatorKeyAsync(user) is null || !await CodeAcceptedAsync(users, user, request.Code, allowRecovery: false))
            return Problem(context, 400, "That code was not accepted. Check the app shows Dental PMS and try the current code.", "MFA_INVALID");
        await users.SetTwoFactorEnabledAsync(user, true);
        var codes = await users.GenerateNewTwoFactorRecoveryCodesAsync(user, 8) ?? [];
        await signIn.RefreshSignInAsync(user);
        context.Response.Headers.CacheControl = "no-store";
        return Results.Ok(new { enabled = true, recoveryCodes = codes });
    }

    private static async Task<IResult> MfaDisableAsync(MfaCodeRequest request, HttpContext context, UserManager<ApplicationUser> users,
        SignInManager<ApplicationUser> signIn)
    {
        var user = await users.GetUserAsync(context.User);
        if (user is null) return Problem(context, 401, "Sign-in required", "AUTH_REQUIRED");
        if (!user.TwoFactorEnabled) return Results.Ok(new { enabled = false });
        if (!await CodeAcceptedAsync(users, user, request.Code, allowRecovery: true))
            return Problem(context, 400, "That code was not accepted.", "MFA_INVALID");
        await users.SetTwoFactorEnabledAsync(user, false);
        await users.ResetAuthenticatorKeyAsync(user);
        await signIn.RefreshSignInAsync(user);
        return Results.Ok(new { enabled = false });
    }

    private static async Task<bool> CodeAcceptedAsync(UserManager<ApplicationUser> users, ApplicationUser user, string? code,
        bool allowRecovery)
    {
        var cleaned = (code ?? "").Replace(" ", "").Replace("-", "");
        if (cleaned.Length is 0 or > 32) return false;
        if (cleaned.Length == 6 && cleaned.All(char.IsAsciiDigit))
            return await users.VerifyTwoFactorTokenAsync(user, TokenOptions.DefaultAuthenticatorProvider, cleaned);
        return allowRecovery && (await users.RedeemTwoFactorRecoveryCodeAsync(user, (code ?? "").Trim())).Succeeded;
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

    private sealed record LoginRequest(string Username, string Password, string? Code = null);
    private sealed record MfaCodeRequest(string Code);
}
