using DentalPMS.Api.Features.Appliances;
using System.Text.Json.Serialization;
using DentalPMS.Api.Features.Auth;
using DentalPMS.Api.Features.Billing;
using DentalPMS.Api.Features.Insurance;
using DentalPMS.Api.Features.Clinical;
using DentalPMS.Api.Features.Dashboard;
using DentalPMS.Api.Features.Manufacturing;
using DentalPMS.Api.Features.Economics;
using DentalPMS.Api.Features.Imaging;
using DentalPMS.Api.Features.Presentation;
using DentalPMS.Api.Features.Presentation.Agent;
using DentalPMS.Api.Features.Materials;
using DentalPMS.Api.Features.Notifications;
using DentalPMS.Api.Features.Optimization;
using DentalPMS.Api.Features.Patients;
using DentalPMS.Api.Features.Practice;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Features.Treatments;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;

var migrateOnly = args.Contains("--migrate", StringComparer.Ordinal);
var builder = WebApplication.CreateBuilder(args.Where(argument => argument != "--migrate").ToArray());
var loopbackDemo = builder.Configuration.GetValue<bool>("Demo:LoopbackHttp");
var cookiePolicy = loopbackDemo ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;

builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole();
builder.Services.AddDbContext<PmsDbContext>((services, options) =>
{
    var connectionString = services.GetRequiredService<IConfiguration>().GetConnectionString("Pms")
        ?? "Host=localhost;Database=dental_pms;Username=dental_pms";
    options.UseNpgsql(connectionString);
});
builder.Services.AddIdentity<ApplicationUser, IdentityRole<Guid>>(options =>
{
    options.Lockout.MaxFailedAccessAttempts = 5;
    options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
    options.Password.RequiredLength = 12;
})
    .AddEntityFrameworkStores<PmsDbContext>()
    .AddDefaultTokenProviders();

builder.Services.AddScoped<StaffCookieEvents>();
builder.Services.AddScoped<StaffSessionService>();
builder.Services.AddScoped<ResourceRegistry>();
builder.Services.AddScoped<BookingService>();
builder.Services.AddScoped<SlotFinder>();
builder.Services.AddScoped<ProductionJobs>();
builder.Services.AddScoped<PlanningSnapshot>();
builder.Services.AddSingleton<ScheduleSignal>();
builder.Services.AddScoped<ScheduleFlow>();
if (builder.Configuration.GetValue<bool>("Production:AutoReplan")) builder.Services.AddHostedService<ScheduleFlowService>();
builder.Services.AddScoped<ApplianceOrderPlanner>();
builder.Services.AddScoped<ApplianceOrderConfirmation>();
builder.Services.AddScoped<ApplianceReprint>();
builder.Services.AddScoped<CaseOptionBuilder>();
builder.Services.AddScoped<PresentationAcceptance>();
builder.Services.AddScoped<PresentationWriter>();
builder.Services.AddSingleton<IPresentationModel, ClaudePresentationWriter>();
builder.Services.AddSingleton<DentalPMS.Api.Features.Agents.AgentSignal>();
builder.Services.AddSingleton<DentalPMS.Api.Features.Agents.IAgentModel, DentalPMS.Api.Features.Agents.ClaudeAgentModel>();
builder.Services.AddScoped<DentalPMS.Api.Features.Agents.AgentModelRunner>();
builder.Services.AddScoped<DentalPMS.Api.Features.Agents.AgentWording>();
builder.Services.AddScoped<DentalPMS.Api.Features.Agents.MessageIntentReader>();
builder.Services.AddScoped<DentalPMS.Api.Features.Agents.ProposalExecutor>();
// Demo branch: tooth segmentation by the separate ML service, when Segmenter:Url is set.
builder.Services.AddHttpClient<DentalPMS.Api.Features.Segmentation.SegmenterClient>(client =>
{
    if (builder.Configuration["Segmenter:Url"] is { Length: > 0 } url) client.BaseAddress = new Uri(url);
    client.Timeout = TimeSpan.FromSeconds(90);
});
builder.Services.AddScoped<DentalPMS.Api.Features.Segmentation.SegmentationService>();
if (!string.IsNullOrWhiteSpace(builder.Configuration["Segmenter:Url"]))
    builder.Services.AddHostedService<DentalPMS.Api.Features.Segmentation.InboxSegmentationWorker>();
builder.Services.AddScoped<DentalPMS.Api.Features.Agents.DisruptionAgent>();
builder.Services.AddScoped<DentalPMS.Api.Features.Agents.MessageAgent>();
if (builder.Configuration.GetValue<bool>("Agents:Enabled")) builder.Services.AddHostedService<DentalPMS.Api.Features.Agents.AgentWorker>();
builder.Services.AddSingleton<IScheduleOptimizer, ScheduleOptimizer>();
builder.Services.AddSingleton(new SimulatorControl
{
    Enabled = builder.Configuration.GetValue<bool>("Demo:PrinterSimulator"),
    Speed = builder.Configuration.GetValue<double?>("Demo:SimulatorSpeed") ?? 10
});
builder.Services.AddNotificationChannels(builder.Configuration);
builder.Services.AddScoped<Notifier>();
builder.Services.AddScoped<PrinterSimulation>();
if (builder.Configuration.GetValue<bool>("Demo:PrinterSimulator")) builder.Services.AddHostedService<PrinterSimulatorService>();
builder.Services.AddMemoryCache();
builder.Services.AddScoped<VisitService>();
builder.Services.AddScoped<TreatmentBooking>();
builder.Services.AddScoped<TreatmentDecisions>();
builder.Services.AddScoped<ProcedureCompletion>();
builder.Services.AddScoped<VisitNoteService>();
builder.Services.AddScoped<LedgerPosting>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.ConfigureApplicationCookie(options =>
{
    options.EventsType = typeof(StaffCookieEvents);
    options.Cookie.Name = "DentalPMS.Session";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = cookiePolicy;
    options.ExpireTimeSpan = TimeSpan.FromHours(8);
    options.SlidingExpiration = false;
});
builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "X-CSRF-TOKEN";
    options.Cookie.Name = "DentalPMS.Csrf";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = cookiePolicy;
});
var authorization = builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
foreach (var permission in Permissions.Matrix)
{
    authorization.AddPolicy(permission.Name, policy => policy.RequireRole(permission.Roles));
}

var dataProtection = builder.Services.AddDataProtection().SetApplicationName("DentalPMS");
if (builder.Configuration["DataProtection:KeyPath"] is { Length: > 0 } keyPath)
{
    dataProtection.PersistKeysToFileSystem(new DirectoryInfo(keyPath));
}

builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddOpenApi();
builder.Services.AddProblemDetails(options =>
{
    options.CustomizeProblemDetails = context =>
    {
        var extensions = context.ProblemDetails.Extensions;
        extensions.TryAdd("traceId", context.HttpContext.TraceIdentifier);
        if (context.Exception is BadHttpRequestException)
        {
            context.ProblemDetails.Title = "The request couldn't be read.";
            context.ProblemDetails.Detail = "Check that every field has a valid value of the right type.";
        }
        extensions.TryAdd("code", context.ProblemDetails.Status switch
        {
            400 => "VALIDATION_ERROR",
            401 => "AUTH_REQUIRED",
            403 => "ACCESS_DENIED",
            404 => "NOT_FOUND",
            409 => "CONFLICT",
            503 => "SERVICE_UNAVAILABLE",
            _ => "UNEXPECTED_ERROR"
        });
    };
});

builder.Services.AddSingleton<DentalPMS.Api.Features.Messaging.IPatientMessageSender, DentalPMS.Api.Features.Messaging.SimulatedMessageSender>();
builder.Services.AddScoped<DentalPMS.Api.Features.Messaging.MessagingService>();
builder.Services.AddHostedService<DentalPMS.Api.Features.Messaging.ReminderWorker>();
// The patient's visit page has no sign-in, so slow down anyone trying many links from one address.
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("visit-page", context => System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions { PermitLimit = 60, Window = TimeSpan.FromMinutes(1) }));
});
builder.Services.AddSingleton<DentalPMS.Api.Features.Claims.IClearinghouse, DentalPMS.Api.Features.Claims.SimulatedClearinghouse>();
builder.Services.AddScoped<DentalPMS.Api.Features.Claims.ClaimService>();
builder.Services.AddHostedService<DentalPMS.Api.Features.Claims.ClaimsWorker>();
builder.Services.AddSingleton<DentalPMS.Api.Features.Payments.ICardProcessor, DentalPMS.Api.Features.Payments.SimulatedCardProcessor>();
builder.Services.AddScoped<DentalPMS.Api.Features.Payments.PaymentService>();
var app = builder.Build();
// Behind the HTTPS proxy on the live server (deploy/compose.prod.yaml): take the visitor's scheme and address from
// the proxy, so secure cookies and per-visitor rate limits work. Off by default; only the proxy can reach the app.
if (app.Configuration.GetValue<bool>("Proxy:TrustForwardedHeaders"))
{
    var forwarded = new ForwardedHeadersOptions
    {
        ForwardedHeaders = Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedFor
            | Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedProto,
    };
    forwarded.KnownIPNetworks.Clear();
    forwarded.KnownProxies.Clear();
    app.UseForwardedHeaders(forwarded);
}
if (migrateOnly)
{
    await using var scope = app.Services.CreateAsyncScope();
    var services = scope.ServiceProvider;
    var database = services.GetRequiredService<PmsDbContext>();
    await database.Database.MigrateAsync();
    if (builder.Configuration["Demo:Password"] is { Length: > 0 } password)
    {
        await DemoSeed.ApplyAsync(services, password, CancellationToken.None);
    }

    return;
}

// A body that can't be read (bad JSON, an unknown choice) is the caller's mistake: answer with its 400, not a 500,
// and keep it out of the error log.
app.UseExceptionHandler(new ExceptionHandlerOptions
{
    StatusCodeSelector = exception => exception is BadHttpRequestException bad ? bad.StatusCode : StatusCodes.Status500InternalServerError,
    SuppressDiagnosticsCallback = context => context.Exception is BadHttpRequestException
});
app.UseStatusCodePages();
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseAuthentication();
// Before authorization, so a request it refuses is written down too.
app.UseMiddleware<DentalPMS.Api.Features.Audit.AuditMiddleware>();
app.UseAuthorization();
app.UseRateLimiter();

var api = app.MapGroup("/api/v1").AddEndpointFilter(async (invocation, next) =>
{
    var context = invocation.HttpContext;
    context.Response.Headers.CacheControl = "no-store";
    var method = context.Request.Method;
    if (!HttpMethods.IsGet(method) && !HttpMethods.IsHead(method) && !HttpMethods.IsOptions(method))
    {
        try
        {
            await context.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(context);
        }
        catch (AntiforgeryValidationException)
        {
            return AuthEndpoints.Problem(context, 400, "Request verification failed", "CSRF_INVALID");
        }
    }

    try
    {
        return await next(invocation);
    }
    catch (DbUpdateConcurrencyException)
    {
        return ApiProblem.Stale(context);
    }
    catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.NumericValueOutOfRange })
    {
        return ApiProblem.Invalid(context, "A number is too large. Check the amounts and try again.");
    }
    // PostgreSQL refuses text with a null character (U+0000). That's bad input, not a server fault.
    catch (Exception exception) when (exception is PostgresException { SqlState: "22021" } ||
        exception.InnerException is PostgresException { SqlState: "22021" })
    {
        return ApiProblem.Invalid(context, "The text contains a character that can't be saved. Remove it and try again.");
    }
    catch (DbUpdateException exception) when (exception.InnerException is PostgresException
    { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "ux_procedure_code" })
    {
        return ApiProblem.Result(context, 409, "That procedure code is already in use.", "PROCEDURE_CODE_EXISTS");
    }
    catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
    {
        return ApiProblem.Result(context, 409, "That already exists. If you typed a name, choose a different one.", "ALREADY_EXISTS");
    }
});
api.MapStaffAuth();
api.MapPracticeEndpoints();
api.MapProcedureCatalog();
api.MapFeeSchedules();
api.MapProcedureSuggestions();
api.MapPatientEndpoints();
api.MapScheduling();
api.MapScheduleBlocks();
api.MapChartEndpoints();
api.MapChartFlagEndpoints();
api.MapVisitNoteEndpoints();
api.MapPerioEndpoints();
DentalPMS.Api.Features.Imaging.ClinicalImageEndpoints.MapClinicalImages(api);
DentalPMS.Api.Features.Clinical.NoteDraftEndpoints.MapNoteDrafts(api);
DentalPMS.Api.Features.Labs.LabCaseEndpoints.MapLabCases(api);
DentalPMS.Api.Features.Reports.DailyOperationsEndpoints.MapDailyOperations(api);
DentalPMS.Api.Features.ScanInbox.ScanInboxEndpoints.MapScanInbox(api);
DentalPMS.Api.Features.Designs.DesignOrderEndpoints.MapDesignOrders(api);
api.MapTreatmentEndpoints();
api.MapProcedureCompletion();
api.MapLedgerEndpoints();
api.MapDashboard();
api.MapProductionEndpoints();
api.MapRecommendations();
api.MapApplianceEndpoints();
api.MapMaterialEndpoints();
api.MapEconomicsEndpoints();
api.MapNotificationEndpoints();
api.MapScheduleFlowEndpoints();
api.MapScanMarkerEndpoints();
api.MapInsuranceEndpoints();
api.MapAccountEndpoints();
DentalPMS.Api.Features.Recall.RecallEndpoints.MapRecallEndpoints(api);
api.MapCheckoutEndpoints();
DentalPMS.Api.Features.Audit.AuditEndpoints.MapAuditEndpoints(api);
DentalPMS.Api.Features.Workday.WorkdayEndpoints.MapWorkdayEndpoints(api);
DentalPMS.Api.Features.Messaging.MessagingEndpoints.MapMessagingEndpoints(api);
DentalPMS.Api.Features.Agents.ProposalEndpoints.MapAgentProposals(api);
DentalPMS.Api.Features.Segmentation.SegmentationEndpoints.MapScanSegmentation(api);
DentalPMS.Api.Features.Intake.VisitPageEndpoints.MapVisitPageEndpoints(api);
DentalPMS.Api.Features.Claims.ClaimEndpoints.MapClaimEndpoints(api);
DentalPMS.Api.Features.Payments.PaymentEndpoints.MapPaymentEndpoints(api);
api.MapPresentationEndpoints();

app.MapGet("/health/live", () => Results.Ok()).AllowAnonymous();
app.MapGet("/health/ready", async (PmsDbContext database, IConfiguration configuration, CancellationToken cancellationToken) =>
{
    if (!await database.Database.CanConnectAsync(cancellationToken) ||
        (await database.Database.GetPendingMigrationsAsync(cancellationToken)).Any())
    {
        return Results.StatusCode(503);
    }

    // Says which writer drafts patient wording; never the key.
    return Results.Ok(new { agent = PresentationWriter.Mode(configuration) });
}).AllowAnonymous();
if (app.Environment.IsDevelopment() || loopbackDemo)
{
    app.MapOpenApi().AllowAnonymous();
}

app.MapFallback("/api/{**path}", () => Results.NotFound()).AllowAnonymous();
app.MapFallback("/health/{**path}", () => Results.NotFound()).AllowAnonymous();
app.MapFallbackToFile("index.html").AllowAnonymous();
await app.RunAsync();

public partial class Program;
