using DentalPMS.Api.Features.Auth;

namespace DentalPMS.Api.Shared;

public static class ApiProblem
{
    public static IResult Invalid(HttpContext context, string message)
    {
        return Result(context, 400, message, "VALIDATION_ERROR");
    }

    public static IResult Stale(HttpContext context)
    {
        return Result(context, 409, "This record changed. Reload it and try again.", "STALE_VERSION");
    }

    public static IResult Result(HttpContext context, int status, string title, string code)
    {
        return Results.Problem(title: title, statusCode: status, extensions: new Dictionary<string, object?>
        {
            ["code"] = code,
            ["traceId"] = context.TraceIdentifier
        });
    }

    public static Guid ActorId(HttpContext context)
    {
        return context.Features.Get<StaffMember>()?.Id
            ?? throw new InvalidOperationException("An authenticated staff context is required.");
    }
}
