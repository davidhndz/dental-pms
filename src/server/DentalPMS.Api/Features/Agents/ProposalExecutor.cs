using System.Globalization;
using System.Text.Json;
using DentalPMS.Api.Features.Appliances;
using DentalPMS.Api.Features.Messaging;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Agents;

internal sealed record ApplyProposalRequest(Guid Version, string Option, string? Reply);

internal sealed record DismissProposalRequest(Guid Version, string? Reason);

/// <summary>
/// Applies one option of a proposal. It refuses if anything the plan read has changed, then runs each step through the
/// service a person would use (booking, visit status, reprint), so every rule, lock and audit entry is the same. The
/// patient reply goes last and only when every step worked.
/// </summary>
internal sealed class ProposalExecutor(
    PmsDbContext database, BookingService bookings, VisitService visits, ApplianceReprint reprint, MessagingService messaging,
    TimeProvider clock)
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<IResult> ApplyAsync(Guid id, ApplyProposalRequest request, HttpContext context, CancellationToken token)
    {
        var proposal = await database.AgentProposals.SingleOrDefaultAsync(item => item.Id == id, token);
        if (proposal is null) return Results.NotFound();
        if (proposal.Version != request.Version) return ApiProblem.Stale(context);
        if (proposal.Status != ProposalStatus.Open || proposal.Outcome == Applying)
            return ApiProblem.Result(context, 409, "This suggestion was already handled.", "PROPOSAL_CLOSED");

        var options = JsonSerializer.Deserialize<List<ProposalOption>>(proposal.OptionsJson, Json) ?? [];
        var option = options.SingleOrDefault(item => item.Key == request.Option);
        if (option is null) return ApiProblem.Invalid(context, "Choose one of the suggested options.");

        var reply = request.Reply is null ? option.Reply : request.Reply.Trim();
        if (reply is { Length: > 0 } && ReplyGuard.Problem(reply, option.When) is { } replyProblem)
            return ApiProblem.Invalid(context, replyProblem);

        var now = clock.GetUtcNow();
        var actor = ApiProblem.ActorId(context);
        var changed = proposal.ExpiresAt <= now ? null : await ChangedAsync(proposal, token);
        if (proposal.ExpiresAt <= now || changed is not null)
        {
            proposal.Status = ProposalStatus.Stale;
            proposal.Outcome = changed ?? "Expired before anyone applied it.";
            proposal.DecidedAt = now;
            proposal.MarkChanged(actor, now);
            await database.SaveChangesAsync(token);
            return ApiProblem.Result(context, 409,
                proposal.ExpiresAt <= now ? "This suggestion expired. Plan the change on the schedule." : $"{changed} Plan the change on the schedule.",
                "STALE_PROPOSAL");
        }

        // Claim it first, so two people pressing Apply at once cannot both run it.
        proposal.ChosenOption = option.Key;
        proposal.DecidedById = actor;
        proposal.DecidedAt = now;
        proposal.Outcome = Applying;
        proposal.MarkChanged(actor, now);
        try
        {
            await database.SaveChangesAsync(token);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ApiProblem.Stale(context);
        }

        var done = new List<string>();
        // Reprints go first: the fitting only moves, and the patient is only told, once the new print really has a time.
        var fitting = option.Steps.FirstOrDefault(step => step.Kind == StepKinds.Move)?.Start;
        foreach (var step in option.Steps.OrderBy(step => step.Kind == StepKinds.Reprint ? 0 : 1))
        {
            bool ok;
            string? detail;
            try
            {
                (ok, detail) = await RunAsync(step, fitting, context, token);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                // Never leave the suggestion stuck as "Applying": record the failure so it can be planned by hand.
                (ok, detail) = (false, "Something went wrong while doing this step.");
            }

            if (!ok)
            {
                // A failed service call may leave half-made changes tracked; drop them before recording the outcome.
                database.ChangeTracker.Clear();
                var failed = await database.AgentProposals.SingleAsync(item => item.Id == id, token);
                failed.Status = ProposalStatus.Failed;
                failed.Outcome = Trim((done.Count > 0 ? "Done: " + string.Join(" ", done) + " " : "") +
                    $"Stopped at \"{step.Summary}\": {detail} No text was sent.");
                failed.MarkChanged(actor, clock.GetUtcNow());
                await database.SaveChangesAsync(token);
                return ApiProblem.Result(context, 409, $"{step.Summary} could not be done: {detail}", "PROPOSAL_STEP_FAILED");
            }

            done.Add(detail ?? step.Summary + ".");
        }

        string? sent = null;
        if (reply is { Length: > 0 })
        {
            var patient = await database.Patients.SingleAsync(item => item.Id == proposal.PatientId, token);
            var visit = option.Steps.FirstOrDefault(step => step.AppointmentId is not null)?.AppointmentId;
            var (message, error) = await messaging.SendAsync(patient, MessageChannel.Text, "Update",
                ReplyGuard.Personalise(reply, patient.FirstName), visit, actor, token);
            sent = message is not null ? "Text sent." : $"Text not sent: {error}";
        }

        var applied = await database.AgentProposals.SingleAsync(item => item.Id == id, token);
        applied.Status = ProposalStatus.Applied;
        applied.Outcome = Trim(string.Join(" ", done.Append(sent ?? "")).Trim());
        applied.MarkChanged(actor, clock.GetUtcNow());

        // Other suggestions for this patient that read a record this one just changed can no longer be applied.
        var others = await database.AgentProposals.Where(item => item.PatientId == applied.PatientId && item.Id != id &&
            item.Status == ProposalStatus.Open).ToListAsync(token);
        foreach (var other in others)
        {
            if (await ChangedAsync(other, token) is null) continue;
            other.Status = ProposalStatus.Stale;
            other.Outcome = "Another suggestion for this patient changed the same visit or print.";
            other.MarkChanged(actor, clock.GetUtcNow());
        }

        await database.SaveChangesAsync(token);
        return Results.Ok(await ProposalQueries.FindAsync(database, id, clock.GetUtcNow(), token));
    }

    public async Task<IResult> DismissAsync(Guid id, DismissProposalRequest request, HttpContext context, CancellationToken token)
    {
        var proposal = await database.AgentProposals.SingleOrDefaultAsync(item => item.Id == id, token);
        if (proposal is null) return Results.NotFound();
        if (proposal.Version != request.Version) return ApiProblem.Stale(context);
        if (proposal.Status != ProposalStatus.Open || proposal.Outcome == Applying)
            return ApiProblem.Result(context, 409, "This suggestion was already handled.", "PROPOSAL_CLOSED");
        if (!FieldValues.Optional(request.Reason, 200)) return ApiProblem.Invalid(context, "Keep the reason under 200 characters.");

        var now = clock.GetUtcNow();
        proposal.Status = ProposalStatus.Dismissed;
        proposal.Outcome = string.IsNullOrWhiteSpace(request.Reason) ? "Dismissed." : $"Dismissed: {request.Reason.Trim()}";
        proposal.DecidedById = ApiProblem.ActorId(context);
        proposal.DecidedAt = now;
        proposal.MarkChanged(proposal.DecidedById, now);
        try
        {
            await database.SaveChangesAsync(token);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ApiProblem.Stale(context);
        }

        return Results.Ok(await ProposalQueries.FindAsync(database, id, now, token));
    }

    private const string Applying = "Applying";

    private async Task<string?> ChangedAsync(AgentProposal proposal, CancellationToken token)
    {
        var basis = JsonSerializer.Deserialize<List<ProposalBasis>>(proposal.BasisJson, Json) ?? [];
        foreach (var item in basis)
        {
            Guid? current = item.Kind switch
            {
                "appointment" => await database.Appointments.Where(row => row.Id == item.Id).Select(row => (Guid?)row.Version).SingleOrDefaultAsync(token),
                "job" => await database.PrintJobs.Where(row => row.Id == item.Id).Select(row => (Guid?)row.Version).SingleOrDefaultAsync(token),
                _ => item.Version
            };
            if (current != item.Version)
                return item.Kind == "appointment" ? "The visit changed since this was suggested." : "The print changed since this was suggested.";
        }

        return null;
    }

    private async Task<(bool Ok, string? Detail)> RunAsync(
        ProposalStep step, DateTimeOffset? fitting, HttpContext context, CancellationToken token)
    {
        switch (step.Kind)
        {
            case StepKinds.Note:
                return (true, null);
            case StepKinds.Cancel:
                {
                    var result = await visits.TransitionAsync(step.AppointmentId!.Value, AppointmentStatus.Cancelled,
                        new VisitActionRequest(step.ExpectedVersion!.Value, step.Reason ?? "Patient asked by text"), context, token);
                    return Succeeded(result) ? (true, "Visit cancelled.") : (false, Problem(result));
                }
            case StepKinds.Move:
                {
                    var current = await AppointmentQueries.FindAsync(database, step.AppointmentId!.Value, token);
                    if (current is null) return (false, "The visit no longer exists.");
                    var start = step.Start!.Value;
                    var minutes = (int)(current.ScheduledEnd - current.ScheduledStart).TotalMinutes;
                    var provider = step.ProviderId ?? current.ProviderId;
                    var exam = current.Exam is { } block && block.ProviderId != provider ? block : null;
                    var request = new AppointmentRequest(current.PatientId, provider, step.OperatoryId ?? current.OperatoryId,
                        current.AppointmentTypeId, start.ToString("O", CultureInfo.InvariantCulture), minutes, step.ExpectedVersion,
                        current.Treatments.Where(item => item.Active).Select(item => item.Id).ToArray(),
                        exam?.ProviderId, exam is null ? null : (int)(exam.Start - current.ScheduledStart).TotalMinutes,
                        exam is null ? null : (int)(exam.End - exam.Start).TotalMinutes);
                    var result = await bookings.SaveAsync(current.Id, request, context, token);
                    return Succeeded(result) ? (true, step.Summary + ".") : (false, Problem(result));
                }
            case StepKinds.Reprint:
                {
                    var result = await reprint.ReprintAsync(step.JobId!.Value, new ReprintRequest(step.JobVersion!.Value), context, token);
                    if (!Succeeded(result)) return (false, Problem(result));
                    var value = result is IValueHttpResult { Value: { } body } ? JsonSerializer.SerializeToElement(body, Json) : default;
                    var scheduled = value.ValueKind == JsonValueKind.Object && value.TryGetProperty("scheduled", out var flag) && flag.GetBoolean();
                    if (scheduled && value.TryGetProperty("readyAt", out var ready) && ready.TryGetDateTimeOffset(out var readyAt))
                    {
                        var zone = TimeZoneInfo.FindSystemTimeZoneById(await database.Practice.Select(item => item.Timezone).SingleAsync(token));
                        var when = MessagingService.When(readyAt, zone);
                        return fitting < readyAt
                            ? (false, $"The reprint is now ready {when}, after the new fitting time, so the fitting was not moved.")
                            : (true, $"Reprint scheduled, ready {when}.");
                    }

                    var reason = value.ValueKind == JsonValueKind.Object && value.TryGetProperty("reason", out var why) ? why.GetString() : null;
                    var queued = $"Reprint queued{(reason is null ? "" : $" ({reason})")}.";
                    return fitting is null ? (true, queued) : (false, $"{queued} It has no print time yet, so the fitting was not moved.");
                }
            default:
                return (false, "Unknown step.");
        }
    }

    private static bool Succeeded(IResult result) => result is IStatusCodeHttpResult { StatusCode: >= 200 and < 300 };

    private static string Problem(IResult result) =>
        result is ProblemHttpResult problem ? problem.ProblemDetails.Title ?? "It was refused." : "It was refused.";

    private static string Trim(string text) => text.Length <= 600 ? text : text[..599] + "…";
}
