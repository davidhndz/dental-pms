using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;

namespace DentalPMS.Api.Features.Auth;

public sealed class StaffCookieEvents(
    SignInManager<ApplicationUser> signIn,
    StaffSessionService staffSessions) : CookieAuthenticationEvents
{
    public override async Task ValidatePrincipal(CookieValidatePrincipalContext context)
    {
        var user = await signIn.ValidateSecurityStampAsync(context.Principal);
        if (user is null ||
            await staffSessions.FindActiveStaffAsync(user.Id, context.HttpContext.RequestAborted) is null)
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
            return;
        }

        // Refresh the request's roles without extending the original session expiry.
        context.ReplacePrincipal(await signIn.CreateUserPrincipalAsync(user));
    }

    public override Task RedirectToLogin(RedirectContext<CookieAuthenticationOptions> context)
    {
        return WriteProblemAsync(context.HttpContext, 401, "Sign-in required", "AUTH_REQUIRED");
    }

    public override Task RedirectToAccessDenied(RedirectContext<CookieAuthenticationOptions> context)
    {
        return WriteProblemAsync(context.HttpContext, 403, "Access denied", "ACCESS_DENIED");
    }

    private static Task WriteProblemAsync(HttpContext context, int status, string title, string code)
    {
        return AuthEndpoints.Problem(context, status, title, code).ExecuteAsync(context);
    }
}
