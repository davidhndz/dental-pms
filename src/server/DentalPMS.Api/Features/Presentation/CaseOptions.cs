using System.Globalization;
using DentalPMS.Api.Features.Appliances;
using DentalPMS.Api.Features.Billing;
using DentalPMS.Api.Features.Insurance;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Features.Imaging;
using DentalPMS.Api.Features.Treatments;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Presentation;

/// <summary>
/// Builds the choices for each treatment the doctor planned: printed here (with the live ready time from the production
/// planner), made by a lab, done in the office, or waiting. Fees and estimates come from plain code, never from a model.
/// Visits booked later (in the office, or fitting a lab-made piece) show the soonest open times. The builder reserves
/// nothing; accepting a choice is a separate step.
/// </summary>
internal sealed class CaseOptionBuilder(
    PmsDbContext database, ApplianceOrderPlanner planner, SlotFinder slots, IConfiguration configuration, TimeProvider clock)
{
    public const int MaxItems = 6;
    private const int ProposedTimes = 3;
    private const int SearchDays = 28;

    public async Task<(IReadOnlyList<PresentedItem>? Items, string? Error)> BuildAsync(
        Guid patientId, Guid? scanId, IReadOnlyList<Guid> itemIds, Guid actor, CancellationToken token)
    {
        if (itemIds.Count is < 1 or > MaxItems || itemIds.Distinct().Count() != itemIds.Count)
            return (null, $"Choose between 1 and {MaxItems} planned treatments to present.");

        if (scanId is Guid scan && !await database.PatientScans.AnyAsync(item => item.Id == scan && item.PatientId == patientId, token))
            return (null, "Choose a scan uploaded for this patient.");

        var items = await database.TreatmentItems.AsNoTracking()
            .Where(item => itemIds.Contains(item.Id) && item.Plan.PatientId == patientId &&
                (item.Status == TreatmentStatus.Proposed || item.Status == TreatmentStatus.Accepted))
            .ToListAsync(token);
        if (items.Count != itemIds.Count)
            return (null, "Each treatment must be planned for this patient and not yet scheduled or decided.");

        var catalogIds = items.Select(item => item.CatalogId).ToArray();
        var codes = await database.Procedures.AsNoTracking().Where(item => catalogIds.Contains(item.Id))
            .ToDictionaryAsync(item => item.Id, item => item.Code, token);
        var profiles = await database.ApplianceProfiles.AsNoTracking().Where(item => catalogIds.Contains(item.Id))
            .ToDictionaryAsync(item => item.Id, token);
        var findings = await database.ToothFindings.AsNoTracking().Where(item => item.PatientId == patientId)
            .Select(item => new ScanMarkerEndpoints.FindingRow(item.Id, item.SupersedesId, item.ToothNumber, item.Condition,
                item.Surfaces, item.Note, item.Resolved)).ToListAsync(token);
        var zone = TimeZoneInfo.FindSystemTimeZoneById(await database.Practice.Select(item => item.Timezone).SingleAsync(token));
        var now = clock.GetUtcNow();
        // Items are estimated in order, so earlier ones use up the deductible and annual maximum for later ones.
        var benefits = await BenefitLedger.ForPatientAsync(database, patientId, now, token);
        var provider = await ProviderForAsync(patientId, actor, token);
        var types = await database.AppointmentTypes.AsNoTracking().Where(item => item.Active)
            .Select(item => new { item.Id, item.Name }).ToListAsync(token);
        var treatmentType = types.FirstOrDefault(item => item.Name == "Treatment")?.Id ?? types.FirstOrDefault()?.Id;

        var built = new List<PresentedItem>();
        foreach (var (item, index) in itemIds.Select(id => items.Single(row => row.Id == id)).Select((item, index) => (item, index)))
        {
            var code = item.ProcedureCode.Length > 0 ? item.ProcedureCode : codes.GetValueOrDefault(item.CatalogId, "");
            var estimate = benefits.Next(item.QuotedFee, code);
            var payments = PaymentPlans.For(estimate.PatientPays);
            var finding = item.FindingId is Guid findingId ? ScanMarkerEndpoints.Latest(findingId, findings) : null;
            var options = new List<CaseOption>();

            if (profiles.TryGetValue(item.CatalogId, out var profile))
            {
                options.Add(await SameDayAsync(item, profile, scanId, estimate, payments, actor, zone, now, token));
                var labReady = LabReady(now, zone);
                options.Add(new CaseOption(OptionKinds.Lab, "Made by an outside lab",
                    profile.Category == "Restorative"
                        ? "We take the scan today and send it out. You wear a temporary until a second visit to fit the final one."
                        : "We send the scan to a dental lab and book a second visit to fit it when it comes back.",
                    true, labReady,
                    "about " + TimeZoneInfo.ConvertTime(labReady, zone).ToString("ddd MMM d", CultureInfo.InvariantCulture),
                    null, null, estimate,
                    payments, $"Usual lab turnaround is {LabDays} working days.",
                    await ProposeAsync(patientId, provider, profile.DeliveryAppointmentTypeId, null, labReady, zone, now, token)));
            }
            else
            {
                var times = treatmentType is Guid type
                    ? await ProposeAsync(patientId, provider, type, item.DurationMinutes, now, zone, now, token)
                    : [];
                options.Add(new CaseOption(OptionKinds.InOffice, "Done here in the office",
                    "We book a visit for this treatment at a time that suits you.", true, null, null, null, null, estimate,
                    payments, null, times));
            }

            options.Add(new CaseOption(OptionKinds.Defer, "Not now",
                "No treatment today. The doctor will look at it again at your next visit.", true, null, null, null, null,
                null, [], null));
            built.Add(new PresentedItem(item.Id, $"item-{index + 1}", finding?.Id ?? item.FindingId,
                finding?.ToothNumber ?? item.ToothNumber, finding?.Condition?.ToString(),
                (finding?.Surfaces ?? item.Surfaces).Select(surface => surface.ToString()).ToArray(), finding?.Note,
                item.ProcedureName, code, "", "", "", options));
        }

        return (built, null);
    }

    /// <summary>Plans the print exactly as the order panel would, so the time shown to the patient is the real one.</summary>
    internal async Task<(OrderPlanResult? Plan, CaseOption Option)> PlanSameDayAsync(
        TreatmentItem item, ApplianceProfile profile, Guid? scanId, BenefitEstimate estimate,
        IReadOnlyList<PaymentOption> payments, Guid actor, TimeZoneInfo zone, DateTimeOffset now, CancellationToken token)
    {
        const string title = "Printed here in the office";
        var description = profile.Category == "Restorative"
            ? "Designed and printed here in the office. No temporary and no second impression."
            : "Printed here from today's scan, then fitted at a short visit.";
        if (scanId is null)
            return (null, new CaseOption(OptionKinds.SameDay, title, description, false, null, null, null, null, estimate, payments,
                "Upload the patient's scan to plan the print."));

        var (plan, error) = await planner.PlanAsync(new OrderPlanRequest(item.Id, scanId.Value, null), actor, token);
        if (plan?.Production is not { } production || plan.Delivery.Count == 0)
            return (plan, new CaseOption(OptionKinds.SameDay, title, description, false, null, null, null, null, estimate, payments,
                plan?.Risk ?? error ?? "No printer or fitting time is open yet."));

        var fitting = plan.Delivery[0];
        var sameDay = TimeZoneInfo.ConvertTime(production.Ready, zone).Date == TimeZoneInfo.ConvertTime(now, zone).Date;
        if (profile.Category == "Restorative")
            description = sameDay
                ? "Designed and printed here while you wait or later today. No temporary and no second impression."
                : "Designed and printed here in the office. No temporary and no second impression.";
        return (plan, new CaseOption(OptionKinds.SameDay, title, description, true, production.Ready,
            When(production.Ready, zone, now), fitting.Start, $"Fitting {When(fitting.Start, zone, now)}", estimate, payments,
            plan.Risk));
    }

    private async Task<CaseOption> SameDayAsync(TreatmentItem item, ApplianceProfile profile, Guid? scanId,
        BenefitEstimate estimate, IReadOnlyList<PaymentOption> payments, Guid actor, TimeZoneInfo zone, DateTimeOffset now,
        CancellationToken token) =>
        (await PlanSameDayAsync(item, profile, scanId, estimate, payments, actor, zone, now, token)).Option;

    /// <summary>The patient's own dentist, else the presenting provider, else whoever is free (null).</summary>
    private async Task<Guid?> ProviderForAsync(Guid patientId, Guid actor, CancellationToken token) =>
        await database.Patients.Where(item => item.Id == patientId && item.PrimaryProvider != null && item.PrimaryProvider.Active)
            .Select(item => item.PrimaryProviderId).SingleOrDefaultAsync(token)
        ?? await database.Providers.Where(item => item.Active && item.StaffId == actor)
            .Select(item => (Guid?)item.Id).FirstOrDefaultAsync(token);

    /// <summary>
    /// The soonest open times, one per day so the patient sees real choices. Tries the chosen provider first, then anyone.
    /// </summary>
    private async Task<IReadOnlyList<ProposedTime>> ProposeAsync(Guid patientId, Guid? provider, Guid type, int? minutes,
        DateTimeOffset from, TimeZoneInfo zone, DateTimeOffset now, CancellationToken token)
    {
        var length = minutes is > 0 ? minutes : null;
        var found = await slots.FindAsync(
            new SlotSearch(patientId, type, length, provider, null, from.ToUniversalTime(), SearchDays, ProposedTimes, PerDay: 1), token);
        if (provider is not null && found is { Slots.Count: 0 })
            found = await slots.FindAsync(
                new SlotSearch(patientId, type, length, null, null, from.ToUniversalTime(), SearchDays, ProposedTimes, PerDay: 1), token);
        return found?.Slots.Select(slot => new ProposedTime(slot.Start, slot.End, slot.ProviderName, When(slot.Start, zone, now)))
            .ToList() ?? [];
    }

    private int LabDays => Math.Clamp(configuration.GetValue<int?>("Presentation:LabTurnaroundDays") ?? 10, 1, 60);

    private DateTimeOffset LabReady(DateTimeOffset now, TimeZoneInfo zone)
    {
        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        for (var added = 0; added < LabDays;)
        {
            day = day.AddDays(1);
            if (day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)) added++;
        }

        var local = day.ToDateTime(new TimeOnly(9, 0));
        return new DateTimeOffset(local, zone.GetUtcOffset(local));
    }

    /// <summary>"today at 2:40 PM", "tomorrow at 9:10 AM" or "Tue Jan 5 at 9:00 AM", in the practice's time zone.</summary>
    internal static string When(DateTimeOffset instant, TimeZoneInfo zone, DateTimeOffset now)
    {
        var local = TimeZoneInfo.ConvertTime(instant, zone);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        var day = DateOnly.FromDateTime(local.DateTime);
        var time = local.ToString("h:mm tt", CultureInfo.InvariantCulture);
        if (day == today) return $"today at {time}";
        if (day == today.AddDays(1)) return $"tomorrow at {time}";
        return $"{local.ToString("ddd MMM d", CultureInfo.InvariantCulture)} at {time}";
    }
}
