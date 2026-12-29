using System.Text.Json;
using DentalPMS.Api.Features.Auth;
using DentalPMS.Api.Features.Manufacturing;
using DentalPMS.Api.Features.Messaging;
using DentalPMS.Api.Features.Notifications;
using DentalPMS.Api.Features.Optimization;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Features.Treatments;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Agents;

/// <summary>
/// Watches for failed prints and drafts the recovery: where a reprint would go and when it is ready, and, if that is
/// after the fitting, the nearest fitting times after it with a text to the patient. The production optimizer and the
/// slot finder choose every time; the model, if any, only words the reason and the text. Nothing runs until staff apply it.
/// </summary>
internal sealed class DisruptionAgent(
    PmsDbContext database, PlanningSnapshot snapshot, IScheduleOptimizer optimizer, SlotFinder slots, AgentWording wording,
    Notifier notifier, IConfiguration configuration, TimeProvider clock, ILogger<DisruptionAgent> logger)
{
    public const string TriggerKind = "print-failed";

    private int BufferMinutes => Math.Clamp(configuration.GetValue<int?>("Agents:FittingBufferMinutes") ?? 30, 0, 240);

    /// <summary>Drafts a plan for every failed print not looked at yet. Returns how many proposals it made.</summary>
    public async Task<int> RunAsync(CancellationToken token)
    {
        var now = clock.GetUtcNow();
        // A week back: a print that failed days ago still needs a plan while its fitting is ahead.
        var since = now.AddDays(-7);
        var failed = await (from job in database.PrintJobs
                            where job.Status == PrintJobStatus.Failed && job.UpdatedAt >= since
                            where !database.PrintJobs.Any(later => later.FabricationRequirementId == job.FabricationRequirementId &&
                                later.AttemptNumber > job.AttemptNumber)
                            where !database.AgentTriggers.Any(seen => seen.Kind == TriggerKind && seen.TriggerId == job.Id)
                            join requirement in database.FabricationRequirements on job.FabricationRequirementId equals requirement.Id
                            join item in database.TreatmentItems on requirement.TreatmentItemId equals item.Id
                            join plan in database.TreatmentPlans on item.PlanId equals plan.Id
                            where item.Status == TreatmentStatus.Accepted || item.Status == TreatmentStatus.Scheduled
                            orderby job.UpdatedAt
                            select new FailedPrint(job.Id, job.Version, job.AttemptNumber, job.PrinterId, job.OutcomeReason,
                                job.SetupMinutes - job.ResinSwapMinutes, job.PrintMinutes, job.UnloadMinutes, job.PostProcessMinutes, requirement.CompatibilityTag,
                                requirement.RequiredBy, requirement.DeliveryAppointmentId, item.ProcedureName, item.CatalogId, plan.PatientId))
            .Take(10).ToListAsync(token);

        var made = 0;
        foreach (var print in failed)
        {
            var trigger = new AgentTrigger
            {
                Id = Guid.NewGuid(),
                Kind = TriggerKind,
                TriggerId = print.JobId,
                PatientId = print.PatientId,
                QueuedAt = now
            };
            database.AgentTriggers.Add(trigger);
            await database.SaveChangesAsync(token);
            try
            {
                var proposal = await PlanAsync(print, token);
                trigger.HandledAt = clock.GetUtcNow();
                trigger.ProposalId = proposal?.Id;
                trigger.Outcome = proposal is null ? "Nothing to plan." : "Proposed.";
                await database.SaveChangesAsync(token);
                if (proposal is not null) made++;
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                logger.LogWarning(error, "Recovery planning for job {JobId} failed", print.JobId);
                database.ChangeTracker.Clear();
                var seen = await database.AgentTriggers.SingleAsync(item => item.Id == trigger.Id, token);
                seen.HandledAt = clock.GetUtcNow();
                seen.Outcome = "Planning failed: " + error.GetType().Name;
                await database.SaveChangesAsync(token);
            }
        }

        return made;
    }

    internal sealed record FailedPrint(Guid JobId, Guid Version, int Attempt, Guid? PrinterId, string? Reason, int Setup, int Print,
        int Unload, int PostProcess, string Tag, DateTimeOffset? RequiredBy, Guid? VisitId, string Procedure, Guid CatalogId, Guid PatientId);

    private async Task<AgentProposal?> PlanAsync(FailedPrint print, CancellationToken token)
    {
        var now = clock.GetUtcNow();
        var zone = TimeZoneInfo.FindSystemTimeZoneById(await database.Practice.Select(item => item.Timezone).SingleAsync(token));
        string When(DateTimeOffset instant) => MessagingService.When(instant, zone);
        var patient = await database.Patients.AsNoTracking().SingleAsync(item => item.Id == print.PatientId, token);
        var printerName = print.PrinterId is Guid printerId
            ? await database.Printers.Where(item => item.Id == printerId).Select(item => item.Name).SingleOrDefaultAsync(token)
            : null;
        var visit = print.VisitId is Guid visitId
            ? await (from appointment in database.Appointments
                     join provider in database.Providers on appointment.ProviderId equals provider.Id
                     join type in database.AppointmentTypes on appointment.AppointmentTypeId equals type.Id
                     where appointment.Id == visitId && appointment.Status == AppointmentStatus.Scheduled && appointment.ScheduledStart > now
                     select new { appointment, provider.DisplayName, provider.StaffId, Type = type.Name }).AsNoTracking().SingleOrDefaultAsync(token)
            : null;
        var appliance = Lower(print.Procedure);

        // Ask the optimizer where a reprint would go, without saving anything.
        var (_, request) = await snapshot.CaptureAsync(token);
        var visitStart = visit?.appointment.ScheduledStart;
        var deadline = print.RequiredBy is DateTimeOffset due && (visitStart is null || due <= visitStart) ? due : visitStart;
        var resin = await (from profile in database.ApplianceProfiles
                           where profile.Id == print.CatalogId
                           select profile.ResinMl).SingleOrDefaultAsync(token);
        var resinName = await database.ResinTypes.Where(item => item.Tag == print.Tag).Select(item => item.Name).SingleOrDefaultAsync(token);
        var probe = new PlanningJob(Guid.NewGuid(), Guid.NewGuid(), $"{print.Procedure} · Attempt {print.Attempt + 1}", print.Tag, deadline,
            true, print.Setup, print.Print, print.Unload, print.PostProcess, resin, resinName);
        var result = optimizer.Optimize(request with { Jobs = request.Jobs.Add(probe) }, token);
        var plan = result.Plans.FirstOrDefault(item => item.JobId == probe.Id);

        var basis = new List<ProposalBasis> { new("job", print.JobId, print.Version) };
        if (visit is not null) basis.Add(new("appointment", visit.appointment.Id, visit.appointment.Version));
        var reprintStep = new ProposalStep(StepKinds.Reprint,
            plan is null ? "Queue a reprint" : $"Reprint on {plan.PrinterName}, ready {When(plan.Ready)}",
            JobId: print.JobId, JobVersion: print.Version);
        var failedText = $"The {appliance} print failed{(printerName is null ? "" : $" on {printerName}")}" +
            (string.IsNullOrWhiteSpace(print.Reason) ? "." : $" ({print.Reason.TrimEnd('.')}).");
        var options = new List<ProposalOption>();
        var wordingOptions = new List<WordingOption>();
        string reason;

        if (plan is null)
        {
            var why = result.Unresolved.FirstOrDefault(item => item.JobId == probe.Id)?.Reason ?? "No printer is free in the next 7 days.";
            options.Add(new("a", "Queue a reprint", why,
                [reprintStep, new(StepKinds.Note, "Check whether the outside lab can make it in time")], null, Recommended: true));
            reason = $"{failedText} No printer can take a reprint in the next 7 days, so consider the outside lab.";
        }
        else if (visit is null || plan.Ready.AddMinutes(BufferMinutes) <= visit.appointment.ScheduledStart)
        {
            int? spare = visit is null ? null : (int)(visit.appointment.ScheduledStart - plan.Ready).TotalMinutes;
            options.Add(new("a", $"Reprint on {plan.PrinterName}",
                visit is null ? $"Ready {When(plan.Ready)}." : $"Ready {When(plan.Ready)}, {spare} minutes before the fitting.",
                [reprintStep], null, Recommended: true));
            reason = visit is null
                ? $"{failedText} A reprint on {plan.PrinterName} is ready {When(plan.Ready)}."
                : $"{failedText} A reprint on {plan.PrinterName} is ready {When(plan.Ready)}, in time for the fitting at {When(visit.appointment.ScheduledStart)}.";
        }
        else
        {
            var appointment = visit.appointment;
            var minutes = (int)(appointment.ScheduledEnd - appointment.ScheduledStart).TotalMinutes;
            var found = await slots.FindAsync(new SlotSearch(appointment.PatientId, appointment.AppointmentTypeId, minutes,
                appointment.ProviderId, null, plan.Ready.AddMinutes(BufferMinutes), 7, 3, PerDay: 2), token);
            var key = 'a';
            foreach (var slot in found?.Slots ?? [])
            {
                var when = When(slot.Start);
                var moveStep = new ProposalStep(StepKinds.Move, $"Move the fitting to {when} with {slot.ProviderName}",
                    appointment.Id, appointment.Version, slot.Start, slot.ProviderId, slot.OperatoryId);
                var template = $"Hi {ReplyGuard.NamePlaceholder}, your {appliance} needs a little more time to make, so we've moved your " +
                    $"fitting to {when}. Reply here if that time doesn't work for you.";
                options.Add(new(key.ToString(), $"Move the fitting to {when}", $"With {slot.ProviderName} in {slot.OperatoryName}.",
                    [moveStep, reprintStep], template, when, Recommended: key == 'a'));
                wordingOptions.Add(new(key.ToString(), moveStep.Summary + ", and reprint", when, template));
                key++;
            }

            options.Add(new(key.ToString(), "Reprint, keep the fitting time",
                $"The {appliance} would be ready {When(plan.Ready)}, after the fitting at {When(appointment.ScheduledStart)}.",
                [reprintStep, new(StepKinds.Note, "Let the patient know they may wait at the fitting")], null,
                Recommended: options.Count == 0));
            reason = $"{failedText} The earliest reprint is ready {When(plan.Ready)}, after the fitting at " +
                $"{When(appointment.ScheduledStart)}, so the plan moves the fitting.";
        }

        var facts = new WordingFacts("production-recovery",
            $"The patient's {appliance} print failed. {(plan is null ? "No reprint time is known." : $"A reprint is ready {When(plan.Ready)}.")}" +
            (visit is null ? "" : $" The fitting was {When(visit.appointment.ScheduledStart)}."),
            reason, wordingOptions);
        var words = wordingOptions.Count == 0 ? AgentWording.Template(facts) : await wording.WriteAsync(facts, token);
        var final = options.Select(option => words.Replies.TryGetValue(option.Key, out var reply) && reply is not null
            ? option with { Reply = reply } : option).ToList();

        var proposal = new AgentProposal
        {
            Id = Guid.NewGuid(),
            Kind = ProposalKind.ProductionRecovery,
            Status = ProposalStatus.Open,
            PatientId = print.PatientId,
            TriggerId = print.JobId,
            Title = $"Print failed: {appliance} for {patient.FirstName} {patient.LastName}",
            Reason = words.WrittenBy == AgentModelRunner.Rules ? reason : words.Reason,
            OptionsJson = JsonSerializer.Serialize(final, ProposalExecutor.Json),
            BasisJson = JsonSerializer.Serialize(basis, ProposalExecutor.Json),
            WrittenBy = words.WrittenBy,
            AgentRunId = words.RunId,
            ExpiresAt = now.AddHours(Math.Clamp(configuration.GetValue<int?>("Agents:ProposalHours") ?? 24, 1, 72))
        };
        proposal.Initialize(null, now);
        database.AgentProposals.Add(proposal);
        await database.SaveChangesAsync(token);

        var recipients = (await notifier.InRolesAsync(token, StaffRoles.Administrator, StaffRoles.OfficeManager)).ToList();
        if (visit is not null) recipients.Add(visit.StaffId);
        await notifier.PublishAsync(new Notice("AgentProposal", "Print failed: plan ready", proposal.Reason, "/production",
            "A failed print has a recovery plan to review."), recipients.Distinct(), token);
        return proposal;
    }

    private static string Lower(string text) =>
        text.Length > 1 && char.IsUpper(text[0]) && !char.IsUpper(text[1]) ? char.ToLowerInvariant(text[0]) + text[1..] : text;
}
