using System.Collections.Immutable;
using System.Globalization;
using DentalPMS.Api.Features.Optimization;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Features.Treatments;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace DentalPMS.Api.Features.Appliances;

/// <summary>
/// Builds one complete, read-only plan for an appliance order: the production schedule (printer, staff, station) and the
/// earliest delivery visit after it. It reserves nothing. Confirming the plan is a separate atomic step.
/// </summary>
internal sealed class ApplianceOrderPlanner(
    PmsDbContext database, PlanningSnapshot snapshot, IScheduleOptimizer optimizer, SlotFinder slots,
    IMemoryCache memory, TimeProvider clock)
{
    public static readonly TimeSpan PlanLifetime = TimeSpan.FromMinutes(10);
    private const int HorizonDays = 21;
    private const int StartLeadMinutes = 30;
    private const int DeliverySearchDays = 28;

    public static string Key(Guid actor, Guid plan) => $"order-plan:{actor}:{plan}";

    public async Task<(OrderPlanResult? Plan, string? Error)> PlanAsync(
        OrderPlanRequest request, Guid actor, CancellationToken token)
    {
        var item = await database.TreatmentItems.AsNoTracking().Include(value => value.Plan)
            .SingleOrDefaultAsync(value => value.Id == request.TreatmentItemId, token);
        if (item is null || item.Status is not (TreatmentStatus.Proposed or TreatmentStatus.Accepted))
            return (null, "Select a proposed or accepted appliance treatment.");

        var profile = await database.ApplianceProfiles.AsNoTracking().SingleOrDefaultAsync(value => value.Id == item.CatalogId, token);
        if (profile is null) return (null, "This treatment is not a manufactured appliance.");

        var patient = await database.Patients.AsNoTracking()
            .SingleOrDefaultAsync(value => value.Id == item.Plan.PatientId && value.Active, token);
        var scan = await database.PatientScans.AsNoTracking().Where(value => value.Id == request.ScanId)
            .Select(value => new { value.PatientId }).SingleOrDefaultAsync(token);
        if (patient is null || scan is null || scan.PatientId != patient.Id)
            return (null, "Upload a scan for this patient before planning.");

        var neededBy = default(DateTimeOffset?);
        if (request.NeededBy is not null)
        {
            if (!ScheduleTime.TryInstant(request.NeededBy, out var parsed) || parsed < clock.GetUtcNow())
                return (null, "Enter a needed-by time in the future.");
            neededBy = parsed;
        }

        var buffer = TimeSpan.FromMinutes(profile.DeliveryBufferMinutes);
        var (revision, captured) = await snapshot.CaptureAsync(token, HorizonDays);
        var from = captured.From.AddMinutes(StartLeadMinutes);
        var resinName = await database.ResinTypes.AsNoTracking().Where(value => value.Tag == profile.CompatibilityTag)
            .Select(value => value.Name).SingleOrDefaultAsync(token);
        var job = new PlanningJob(Guid.NewGuid(), Guid.Empty, item.ProcedureName, profile.CompatibilityTag,
            neededBy - buffer, true, profile.SetupMinutes, profile.PrintMinutes, profile.UnloadMinutes, profile.PostProcessMinutes,
            profile.ResinMl, resinName);
        var result = optimizer.Optimize(captured with { From = from, Jobs = [job] }, token);
        var plan = result.Plans.FirstOrDefault();
        var zone = captured.Zone;
        var id = Guid.NewGuid();
        var expires = clock.GetUtcNow() + PlanLifetime;

        if (plan is null)
        {
            var reason = result.Unresolved.FirstOrDefault()?.Reason ?? "No feasible production plan was found.";
            var blocked = new OrderPlanResult(id, revision, expires, item.Id, patient.Id, request.ScanId, item.ProcedureName,
                neededBy, null, [], reason, $"Cannot plan {item.ProcedureName} yet. {reason}", profile.Id);
            memory.Set(Key(actor, id), new StoredOrderPlan(blocked, null), PlanLifetime);
            return (blocked, null);
        }

        var delivery = await FindDeliveryAsync(patient.Id, patient.PrimaryProviderId, profile, plan.Ready + buffer, token);
        string? risk = null;
        if (delivery.Count == 0)
            risk = $"No open fitting visit in the {DeliverySearchDays} days after the appliance is ready.";
        else if (neededBy is { } due && delivery[0].Start > due)
            risk = $"The earliest fitting is {Format(delivery[0].Start, zone)}, after the needed-by time {Format(due, zone)}.";

        var production = new ProductionStages(plan.PrinterName, plan.StationName, plan.SetupStaffName, plan.UnloadStaffName,
            plan.PostProcessStaffName, plan.Start, plan.Ready,
            [
                new("Setup", plan.Start, plan.SetupEnd, plan.SetupStaffName),
                new("Print", plan.SetupEnd, plan.PrintEnd, plan.PrinterName),
                new("Unload", plan.UnloadStart, plan.Release, plan.UnloadStaffName),
                new("Wash and cure", plan.PostProcessStart, plan.Ready, plan.PostProcessStaffName)
            ]);
        var summary = $"Print starts {Format(plan.Start, zone)} on {plan.PrinterName} and is ready {Format(plan.Ready, zone)}." +
            (delivery.Count > 0
                ? $" Fitting {Format(delivery[0].Start, zone)} with {delivery[0].ProviderName} in {delivery[0].OperatoryName}."
                : " No fitting visit is available yet.") +
            (plan.ResinSwap ? " The printer needs a resin refill or swap first (about 15 extra setup minutes)." : "");
        var stored = new OrderPlanResult(id, revision, expires, item.Id, patient.Id, request.ScanId, item.ProcedureName,
            neededBy, production, delivery, risk, summary, profile.Id);
        memory.Set(Key(actor, id), new StoredOrderPlan(stored, plan), PlanLifetime);
        return (stored, null);
    }

    public StoredOrderPlan? Get(Guid actor, Guid id)
    {
        var stored = memory.Get<StoredOrderPlan>(Key(actor, id));
        return stored is not null && stored.Plan.ExpiresAt > clock.GetUtcNow() ? stored : null;
    }

    private async Task<IReadOnlyList<SuggestedSlot>> FindDeliveryAsync(
        Guid patientId, Guid? primaryProvider, ApplianceProfile profile, DateTimeOffset readyForPatient, CancellationToken token)
    {
        SlotSearch Search(Guid? provider) => new(patientId, profile.DeliveryAppointmentTypeId, null, provider, null,
            readyForPatient, DeliverySearchDays, 3);
        var found = primaryProvider is Guid provider ? await slots.FindAsync(Search(provider), token) : null;
        found = found?.Slots.Count > 0 ? found : await slots.FindAsync(Search(null), token);
        return found?.Slots ?? [];
    }

    private static string Format(DateTimeOffset instant, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTime(instant, zone).ToString("ddd MMM d, h:mm tt", CultureInfo.InvariantCulture);
}

internal sealed record OrderPlanRequest(Guid TreatmentItemId, Guid ScanId, string? NeededBy);

internal sealed record OrderPlanResult(
    Guid Id, long Revision, DateTimeOffset ExpiresAt, Guid TreatmentItemId, Guid PatientId, Guid ScanId,
    string Appliance, DateTimeOffset? NeededBy, ProductionStages? Production, IReadOnlyList<SuggestedSlot> Delivery,
    string? Risk, string Summary, Guid ProfileId);

internal sealed record ProductionStages(
    string Printer, string Station, string SetupStaff, string UnloadStaff, string PostProcessStaff,
    DateTimeOffset Start, DateTimeOffset Ready, IReadOnlyList<ProductionStage> Stages);

internal sealed record ProductionStage(string Name, DateTimeOffset Start, DateTimeOffset End, string Resource);

internal sealed record StoredOrderPlan(OrderPlanResult Plan, RecommendedJob? Job);

internal sealed record ConfirmOrderRequest(int? DeliveryIndex, bool AcceptRisk);
