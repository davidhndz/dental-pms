using System.Text.Json;
using DentalPMS.Api.Features.Manufacturing;
using DentalPMS.Api.Features.Messaging;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Agents;

/// <summary>
/// Reads patient texts that are not keywords and, when one asks to move, cancel or says they are late, drafts the change
/// with real openings and a reply. The slot finder and booking rules choose the times; the reader only says what the
/// patient wants, in fixed values. Questions and anything unclear are left to the front desk, as before.
/// </summary>
internal sealed class MessageAgent(
    PmsDbContext database, SlotFinder slots, MessageIntentReader reader, AgentWording wording, IConfiguration configuration,
    TimeProvider clock, ILogger<MessageAgent> logger)
{
    public const string TriggerKind = "message";

    private int BufferMinutes => Math.Clamp(configuration.GetValue<int?>("Agents:FittingBufferMinutes") ?? 30, 0, 240);

    public static AgentTrigger Queue(PatientMessage message, DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(),
        Kind = TriggerKind,
        TriggerId = message.Id,
        PatientId = message.PatientId,
        QueuedAt = now
    };

    /// <summary>Reads every queued text. Returns how many proposals it made.</summary>
    public async Task<int> RunAsync(CancellationToken token)
    {
        var queued = await database.AgentTriggers.Where(item => item.Kind == TriggerKind && item.HandledAt == null)
            .OrderBy(item => item.QueuedAt).Take(10).ToListAsync(token);
        var made = 0;
        foreach (var trigger in queued)
        {
            try
            {
                var (proposal, outcome) = await PlanAsync(trigger, token);
                trigger.HandledAt = clock.GetUtcNow();
                trigger.ProposalId = proposal?.Id;
                trigger.Outcome = outcome;
                await database.SaveChangesAsync(token);
                if (proposal is not null) made++;
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                logger.LogWarning(error, "Reading message {MessageId} failed", trigger.TriggerId);
                database.ChangeTracker.Clear();
                var seen = await database.AgentTriggers.SingleAsync(item => item.Id == trigger.Id, token);
                seen.HandledAt = clock.GetUtcNow();
                seen.Outcome = "Reading failed: " + error.GetType().Name;
                await database.SaveChangesAsync(token);
            }
        }

        return made;
    }

    private async Task<(AgentProposal? Proposal, string Outcome)> PlanAsync(AgentTrigger trigger, CancellationToken token)
    {
        var now = clock.GetUtcNow();
        var message = await database.PatientMessages.AsNoTracking().SingleOrDefaultAsync(item => item.Id == trigger.TriggerId, token);
        if (message is null) return (null, "The message is gone.");
        var patient = await database.Patients.AsNoTracking().SingleAsync(item => item.Id == message.PatientId, token);
        var preference = await database.ContactPreferences.AsNoTracking().SingleOrDefaultAsync(item => item.PatientId == patient.Id, token);
        if (preference?.TextOptedOutAt is not null) return (null, "The patient opted out of texts.");
        if (await database.AgentProposals.AnyAsync(item => item.PatientId == patient.Id && item.Kind == ProposalKind.ScheduleChange &&
                item.Status == ProposalStatus.Open && item.ExpiresAt > now && item.TriggerId != message.Id, token))
            return (null, "A suggestion for this patient is already waiting.");

        var zone = TimeZoneInfo.FindSystemTimeZoneById(await database.Practice.Select(item => item.Timezone).SingleAsync(token));
        string When(DateTimeOffset instant) => MessagingService.When(instant, zone);
        var visit = await (from appointment in database.Appointments
                           join provider in database.Providers on appointment.ProviderId equals provider.Id
                           join kind in database.AppointmentTypes on appointment.AppointmentTypeId equals kind.Id
                           where appointment.PatientId == patient.Id && appointment.Status == AppointmentStatus.Scheduled &&
                                 appointment.ScheduledStart > now.AddMinutes(-30)
                           orderby appointment.ScheduledStart
                           select new Visit(appointment.Id, appointment.Version, appointment.PatientId, appointment.ProviderId,
                               appointment.AppointmentTypeId, appointment.ScheduledStart, appointment.ScheduledEnd, provider.DisplayName,
                               kind.Name)).AsNoTracking().FirstOrDefaultAsync(token);

        var (intent, readBy, readRun) = await reader.ReadAsync(message.Body, patient.FirstName, patient.LastName,
            visit is null ? null : $"{visit.Type} visit {When(visit.Start)}", token);
        if (intent.Kind is IntentKind.Confirm or IntentKind.Question or IntentKind.Other)
            return (null, $"No change asked ({intent.Kind.ToString().ToLowerInvariant()}).");
        if (!intent.Confident) return (null, "Not sure what the patient wants; left for the front desk.");
        if (visit is null) return (null, "The patient has no upcoming visit to change.");

        var minutes = (int)(visit.End - visit.Start).TotalMinutes;
        var type = visit.Type.ToLowerInvariant();
        var name = $"{patient.FirstName} {patient.LastName}";
        var print = await PrintAsync(visit.Id, token);
        var earliest = print.ReadyAt is DateTimeOffset ready ? ready.AddMinutes(BufferMinutes) : now;
        var options = new List<ProposalOption>();
        var wordingOptions = new List<WordingOption>();
        string title, reason, situation;

        void AddMove(SuggestedSlot slot, string? detail, bool recommended)
        {
            var when = When(slot.Start);
            var key = ((char)('a' + options.Count)).ToString();
            var step = new ProposalStep(StepKinds.Move, $"Move the {type} visit to {when} with {slot.ProviderName}", visit.Id, visit.Version,
                slot.Start, slot.ProviderId, slot.OperatoryId);
            var template = $"Hi {ReplyGuard.NamePlaceholder}, you're all set: we've moved your {type} visit to {when} with " +
                $"{slot.ProviderName}. Reply here if you need a different time.";
            options.Add(new(key, $"Move to {when}", detail ?? $"With {slot.ProviderName} in {slot.OperatoryName}.", [step], template, when,
                recommended));
            wordingOptions.Add(new(key, step.Summary, when, template));
        }

        switch (intent.Kind)
        {
            case IntentKind.Reschedule:
                {
                    var (search, wanted) = Search(intent, visit, minutes, earliest, zone, now);
                    var found = (await slots.FindAsync(search, token))?.Slots ?? [];
                    var fallback = false;
                    if (found.Count == 0 && wanted)
                    {
                        fallback = true;
                        found = (await slots.FindAsync(new SlotSearch(visit.PatientId, visit.TypeId, minutes, visit.ProviderId, null,
                            Later(now, earliest), 14, 3, PerDay: 1), token))?.Slots ?? [];
                    }

                    var asked = intent.Describe();
                    foreach (var slot in found.Where(slot => slot.Start != visit.Start).Take(3))
                        AddMove(slot, fallback ? $"Nearest opening; nothing matched {asked}. With {slot.ProviderName}." : null, options.Count == 0);
                    if (options.Count == 0) return (null, "No openings in the next two weeks; left for the front desk.");
                    title = $"{name} asked to reschedule";
                    reason = $"{name} asked to move the {type} visit on {When(visit.Start)} to {asked}. " +
                        (fallback ? $"Nothing matched, so these are the nearest openings." : $"{options.Count} opening{(options.Count == 1 ? "" : "s")} match.");
                    situation = $"The patient asked to move their {type} visit on {When(visit.Start)} to {asked}.";
                    break;
                }
            case IntentKind.Cancel:
                {
                    var when = When(visit.Start);
                    var steps = new List<ProposalStep>
                    {
                        new(StepKinds.Cancel, $"Cancel the {type} visit on {when}", visit.Id, visit.Version, Reason: "Patient cancelled by text")
                    };
                    if (print.Name is not null && print.NotStarted)
                        steps.Add(new(StepKinds.Note, $"Pause the {print.Name} print for this visit on Production"));
                    var template = $"Hi {ReplyGuard.NamePlaceholder}, your {type} visit on {when} is cancelled. Reply here or call us when " +
                        "you'd like to book again.";
                    options.Add(new("a", "Cancel the visit", $"The {type} visit on {when} with {visit.Provider}.", steps, template, when, true));
                    wordingOptions.Add(new("a", steps[0].Summary, when, template));
                    var nearest = (await slots.FindAsync(new SlotSearch(visit.PatientId, visit.TypeId, minutes, visit.ProviderId, null,
                        Later(now, earliest), 14, 1, PerDay: 1), token))?.Slots ?? [];
                    foreach (var slot in nearest) AddMove(slot, $"Offer the nearest opening instead. With {slot.ProviderName}.", false);
                    title = $"{name} asked to cancel";
                    reason = $"{name} asked to cancel the {type} visit on {when}." +
                        (print.Name is not null && print.NotStarted ? $" A {print.Name} is being made for it." : "");
                    situation = $"The patient asked to cancel their {type} visit on {when}.";
                    break;
                }
            case IntentKind.RunningLate:
                {
                    if (visit.Start > now.AddHours(4)) return (null, "Running late, but the next visit is not today.");
                    var late = intent.MinutesLate;
                    var lateText = late is int m ? $"about {m} minutes" : "late";
                    var template = $"Hi {ReplyGuard.NamePlaceholder}, thanks for letting us know. We'll see you soon.";
                    options.Add(new("a", "Keep the visit", $"Tell the team {name} is running {lateText}.",
                        [new ProposalStep(StepKinds.Note, $"{name} is running {lateText}")], template, null, late is null or < 15));
                    wordingOptions.Add(new("a", "Keep the visit as booked", null, template));
                    if (late is >= 15)
                    {
                        var local = TimeZoneInfo.ConvertTime(now, zone);
                        var today = (await slots.FindAsync(new SlotSearch(visit.PatientId, visit.TypeId, minutes, visit.ProviderId, null,
                            Later(now.AddMinutes(late.Value), earliest), 1, 2, LocalTo: new TimeOnly(23, 0)), token))?.Slots ?? [];
                        foreach (var slot in today.Where(slot => TimeZoneInfo.ConvertTime(slot.Start, zone).Date == local.Date))
                            AddMove(slot, $"Later today, with {slot.ProviderName}.", options.Count == 1);
                    }

                    title = $"{name} is running late";
                    reason = $"{name} is running {lateText} for the {type} visit at {When(visit.Start)}." +
                        (options.Count > 1 ? " A later time today is open." : "");
                    situation = $"The patient is running {lateText} for their {type} visit.";
                    break;
                }
            default:
                return (null, "No change asked.");
        }

        if (print.Name is not null && print.ReadyAt is DateTimeOffset readyAt)
            reason += $" The {print.Name} is ready {When(readyAt)}, so no earlier time is offered.";
        else if (print.Name is not null && print.Failed)
            reason += $" The {print.Name} print failed; check its recovery plan on Production before confirming.";
        else if (print.Name is not null && print.NotStarted)
            reason += $" The {print.Name} has no print time yet; check Production before confirming.";

        var facts = new WordingFacts("message-triage", situation, reason, wordingOptions);
        var words = await wording.WriteAsync(facts, token);
        var final = options.Select(option => words.Replies.TryGetValue(option.Key, out var reply) && reply is not null
            ? option with { Reply = reply } : option).ToList();
        var basis = new List<ProposalBasis> { new("appointment", visit.Id, visit.Version) };
        var writer = readBy == AgentModelRunner.Rules && words.WrittenBy == AgentModelRunner.Rules ? AgentModelRunner.Rules
            : words.WrittenBy != AgentModelRunner.Rules ? words.WrittenBy : readBy;
        var proposal = new AgentProposal
        {
            Id = Guid.NewGuid(),
            Kind = ProposalKind.ScheduleChange,
            Status = ProposalStatus.Open,
            PatientId = patient.Id,
            TriggerId = message.Id,
            Title = title,
            Reason = words.WrittenBy == AgentModelRunner.Rules ? reason : words.Reason,
            Quote = message.Body.Length <= 500 ? message.Body : message.Body[..499] + "…",
            OptionsJson = JsonSerializer.Serialize(final, ProposalExecutor.Json),
            BasisJson = JsonSerializer.Serialize(basis, ProposalExecutor.Json),
            WrittenBy = writer,
            AgentRunId = words.RunId ?? readRun,
            ExpiresAt = now.AddHours(Math.Clamp(configuration.GetValue<int?>("Agents:ProposalHours") ?? 24, 1, 72))
        };
        proposal.Initialize(null, now);
        database.AgentProposals.Add(proposal);
        await database.SaveChangesAsync(token);
        return (proposal, $"Proposed ({intent.Kind}).");
    }

    private sealed record Visit(Guid Id, Guid Version, Guid PatientId, Guid ProviderId, Guid TypeId, DateTimeOffset Start, DateTimeOffset End,
        string Provider, string Type);

    private sealed record PrintState(string? Name, DateTimeOffset? ReadyAt, bool NotStarted, bool Failed = false);

    /// <summary>The appliance being made for this visit, if any, and when it will be ready.</summary>
    private async Task<PrintState> PrintAsync(Guid visitId, CancellationToken token)
    {
        var job = await (from requirement in database.FabricationRequirements
                         join item in database.TreatmentItems on requirement.TreatmentItemId equals item.Id
                         join print in database.PrintJobs on requirement.Id equals print.FabricationRequirementId
                         where requirement.DeliveryAppointmentId == visitId
                         orderby print.AttemptNumber descending
                         select new { item.ProcedureName, print.Status, print.PredictedReadyAt, print.ActualReadyAt })
            .AsNoTracking().FirstOrDefaultAsync(token);
        if (job is null || job.Status is PrintJobStatus.Cancelled) return new(null, null, false);
        var name = job.ProcedureName.Length > 1 && char.IsUpper(job.ProcedureName[0]) && !char.IsUpper(job.ProcedureName[1])
            ? char.ToLowerInvariant(job.ProcedureName[0]) + job.ProcedureName[1..] : job.ProcedureName;
        if (job.Status == PrintJobStatus.Ready) return new(name, null, false);
        var notStarted = job.Status is PrintJobStatus.Queued or PrintJobStatus.Scheduled or PrintJobStatus.Failed;
        return new(name, job.Status == PrintJobStatus.Failed ? null : job.PredictedReadyAt, notStarted, job.Status == PrintJobStatus.Failed);
    }

    private static DateTimeOffset Later(DateTimeOffset a, DateTimeOffset b) => a > b ? a : b;

    /// <summary>Turns the patient's preference into a slot search. Returns whether they stated any preference.</summary>
    private static (SlotSearch Search, bool Wanted) Search(MessageIntent intent, Visit visit, int minutes, DateTimeOffset earliest,
        TimeZoneInfo zone, DateTimeOffset now)
    {
        var local = TimeZoneInfo.ConvertTime(now, zone);
        DateTimeOffset LocalMidnight(DateTime day) =>
            new DateTimeOffset(day.Date, zone.GetUtcOffset(day.Date)).ToUniversalTime();
        var from = Later(now, earliest);
        var days = 14;
        if (intent.Tomorrow)
        {
            from = Later(from, LocalMidnight(local.Date.AddDays(1)));
            days = 1;
        }
        else if (intent.WeekOffset > 0)
        {
            var toMonday = ((int)DayOfWeek.Monday - (int)local.DayOfWeek + 7) % 7;
            var monday = local.Date.AddDays(toMonday == 0 ? 7 : toMonday);
            from = Later(from, LocalMidnight(monday.AddDays(7 * (intent.WeekOffset - 1))));
            days = 7;
        }

        TimeOnly? start = intent.TimeOfDay switch { "morning" => new(7, 0), "afternoon" => new(12, 0), "evening" => new(16, 0), _ => null };
        TimeOnly? end = intent.TimeOfDay switch { "morning" => new(12, 0), "afternoon" => new(17, 0), "evening" => new(21, 0), _ => null };
        if (intent.AfterHour is int after) start = new TimeOnly(after, 0);
        if (intent.BeforeHour is int before) end = new TimeOnly(before, 0);
        var wanted = intent.Days.Count > 0 || start is not null || end is not null || intent.Tomorrow || intent.WeekOffset > 0;
        return (new SlotSearch(visit.PatientId, visit.TypeId, minutes, visit.ProviderId, null, from, days, 3,
            intent.Days.Count > 0 ? intent.Days : null, start, end, PerDay: 1), wanted);
    }
}
