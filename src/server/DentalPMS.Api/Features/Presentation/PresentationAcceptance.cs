using System.Text.Json;
using DentalPMS.Api.Features.Appliances;
using DentalPMS.Api.Features.Billing;
using DentalPMS.Api.Features.Treatments;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Presentation;

/// <summary>
/// Turns the patient's signed choices into real work. A printed-here choice is re-planned first; if the ready time has
/// moved later the presentation is updated and the patient is asked again. Otherwise the existing order confirmation
/// accepts the treatment, schedules the print and books the fitting visit in one transaction. Lab and in-office choices
/// accept the treatment for booking. Waiting changes nothing.
/// </summary>
internal sealed class PresentationAcceptance(
    PmsDbContext database, CaseOptionBuilder builder, ApplianceOrderConfirmation confirmation, TimeProvider clock)
{
    private static readonly TimeSpan Slip = TimeSpan.FromMinutes(5);
    private static readonly byte[] PngMagic = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    public async Task<IResult> AcceptAsync(Guid id, AcceptRequest request, HttpContext context, CancellationToken token)
    {
        var actor = ApiProblem.ActorId(context);
        var presentation = await database.CasePresentations.SingleOrDefaultAsync(item => item.Id == id, token);
        if (presentation is null) return Results.NotFound();
        if (presentation.Version != request.Version) return ApiProblem.Stale(context);
        if (presentation.Status == PresentationStatus.Draft)
            return ApiProblem.Result(context, 409, "The doctor approves the wording before the patient can accept.", "PRESENTATION_NOT_PRESENTED");
        if (presentation.Status != PresentationStatus.Presented)
            return ApiProblem.Result(context, 409, "This presentation is already decided.", "PRESENTATION_LOCKED");

        var name = request.SignatureName?.Trim();
        var signature = Signature(request.Signature);
        if (name is not { Length: >= 2 and <= 100 } || signature is null)
            return ApiProblem.Invalid(context, "Type the patient's name and sign in the box.");

        var content = PresentationEndpoints.Deserialize(presentation.Content);
        var choices = request.Choices ?? [];
        if (choices.Length != content.Items.Count ||
            content.Items.Any(item => choices.Count(choice => choice.TreatmentItemId == item.TreatmentItemId) != 1))
            return ApiProblem.Invalid(context, "Choose one option for every treatment.");

        foreach (var choice in choices)
        {
            var item = content.Items.Single(row => row.TreatmentItemId == choice.TreatmentItemId);
            var option = item.Options.SingleOrDefault(row => row.Kind == choice.Kind);
            if (option is not { Available: true } || (choice.Months != 0 && option.Payments.All(payment => payment.Months != choice.Months)))
                return ApiProblem.Invalid(context, $"Choose an available option and payment plan for {item.Procedure}.");
        }

        var now = clock.GetUtcNow();
        var zone = TimeZoneInfo.FindSystemTimeZoneById(await database.Practice.Select(item => item.Timezone).SingleAsync(token));
        var outcomes = new List<PresentationChoice>();

        // 1. Printed-here choices go through the order confirmation, one at a time, after a fresh plan.
        foreach (var choice in choices.Where(choice => choice.Kind == OptionKinds.SameDay))
        {
            var presented = content.Items.Single(row => row.TreatmentItemId == choice.TreatmentItemId);
            var stored = presented.Options.Single(row => row.Kind == OptionKinds.SameDay);
            var payment = Payment(stored, choice.Months);
            var existing = await database.FabricationRequirements.AsNoTracking()
                .Where(row => row.TreatmentItemId == choice.TreatmentItemId)
                .Select(row => new { row.Id, row.DeliveryAppointmentId }).SingleOrDefaultAsync(token);
            if (existing is not null)
            {
                outcomes.Add(new PresentationChoice(choice.TreatmentItemId, choice.Kind!, choice.Months, "Already ordered",
                    stored.ReadyAt, stored.FittingStart, null, existing.DeliveryAppointmentId, payment));
                continue;
            }

            var item = await database.TreatmentItems.AsNoTracking().SingleAsync(row => row.Id == choice.TreatmentItemId, token);
            var profile = await database.ApplianceProfiles.AsNoTracking().SingleOrDefaultAsync(row => row.Id == item.CatalogId, token);
            if (profile is null || stored.Estimate is null)
                return ApiProblem.Invalid(context, $"{presented.Procedure} is not printed in the office.");

            var (plan, fresh) = await builder.PlanSameDayAsync(item, profile, presentation.ScanId, stored.Estimate,
                stored.Payments, actor, zone, now, token);
            if (plan is null || !fresh.Available || fresh.ReadyAt is null || stored.ReadyAt is null || fresh.ReadyAt > stored.ReadyAt + Slip)
            {
                content = Replace(content, presented.TreatmentItemId, fresh);
                presentation.Content = PresentationEndpoints.Serialize(content);
                presentation.MarkChanged(actor, now);
                await database.SaveChangesAsync(token);
                return fresh.Available
                    ? ApiProblem.Result(context, 409,
                        $"The printed-here time for {presented.Procedure} moved to {fresh.ReadyText}. Show the patient the new time and confirm again.",
                        "READY_TIME_CHANGED")
                    : ApiProblem.Result(context, 409,
                        $"{presented.Procedure} can no longer be printed in time: {fresh.Note} Choose another option.",
                        "SAME_DAY_UNAVAILABLE");
            }

            var confirmed = await confirmation.ConfirmAsync(plan.Id, new ConfirmOrderRequest(choice.FittingIndex ?? 0, true), context, token);
            if (confirmed is not IStatusCodeHttpResult { StatusCode: 200 } || confirmed is not IValueHttpResult { Value: { } value })
                return confirmed;

            var result = JsonSerializer.SerializeToElement(value, PresentationEndpoints.Json);
            outcomes.Add(new PresentationChoice(choice.TreatmentItemId, choice.Kind!, choice.Months, "Printing booked",
                result.GetProperty("readyAt").GetDateTimeOffset(), result.GetProperty("fittingStart").GetDateTimeOffset(),
                result.GetProperty("jobId").GetGuid(), result.GetProperty("appointmentId").GetGuid(), payment));
        }

        // 2. Everything else, and the signed record, in one transaction.
        await using var transaction = await database.Database.BeginTransactionAsync(token);
        foreach (var choice in choices.Where(choice => choice.Kind != OptionKinds.SameDay))
        {
            var presented = content.Items.Single(row => row.TreatmentItemId == choice.TreatmentItemId);
            var option = presented.Options.Single(row => row.Kind == choice.Kind);
            if (choice.Kind is OptionKinds.Lab or OptionKinds.InOffice)
            {
                var item = await database.TreatmentItems.SingleAsync(row => row.Id == choice.TreatmentItemId, token);
                if (item.Status == TreatmentStatus.Proposed && item.TryTransition(TreatmentStatus.Accepted, actor, now))
                {
                    database.TreatmentDecisions.Add(new TreatmentDecision
                    {
                        Id = Guid.NewGuid(),
                        TreatmentItemId = item.Id,
                        Decision = TreatmentStatus.Accepted,
                        RecordedById = actor,
                        RecordedAt = now,
                        QuotedFee = item.QuotedFee
                    });
                }

                // An outside-lab choice becomes a lab case waiting to be sent, so it shows on the Production page.
                if (choice.Kind == OptionKinds.Lab)
                    await Labs.LabCaseEndpoints.PlanForAcceptedAsync(database, item, presentation.PatientId, actor, now, token);
            }

            outcomes.Add(new PresentationChoice(choice.TreatmentItemId, choice.Kind!, choice.Months,
                choice.Kind switch
                {
                    OptionKinds.Lab => "Accepted, to be sent to the lab",
                    OptionKinds.InOffice => "Accepted, ready to book",
                    _ => "Waiting for now"
                },
                option.ReadyAt, null, null, null, Payment(option, choice.Months)));
        }

        // A monthly plan the patient chose becomes a payment plan on their account, starting today.
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        foreach (var choice in choices.Where(choice => choice.Months > 0 && choice.Kind != OptionKinds.Defer))
        {
            var presented = content.Items.Single(row => row.TreatmentItemId == choice.TreatmentItemId);
            var option = presented.Options.Single(row => row.Kind == choice.Kind);
            if (option.Estimate is not { PatientPays: > 0 } estimate) continue;
            database.PaymentPlans.Add(AccountEndpoints.Create(presentation.PatientId,
                $"{presented.Procedure}: {Payment(option, choice.Months)}", estimate.PatientPays, choice.Months, today,
                presentation.Id, actor, now));
        }

        presentation.Choices = JsonSerializer.Serialize(
            content.Items.Select(item => outcomes.Single(outcome => outcome.TreatmentItemId == item.TreatmentItemId)).ToList(),
            PresentationEndpoints.Json);
        presentation.SignatureName = name;
        presentation.Signature = signature;
        presentation.Status = PresentationStatus.Accepted;
        presentation.DecidedAt = now;
        presentation.DecidedById = actor;
        presentation.MarkChanged(actor, now);
        await database.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        return Results.Ok(await PresentationEndpoints.ResponseAsync(presentation, database, token));
    }

    private static string? Payment(CaseOption option, int months) =>
        option.Estimate is null ? null : option.Payments.FirstOrDefault(payment => payment.Months == months)?.Label;

    private static PresentationContent Replace(PresentationContent content, Guid itemId, CaseOption fresh) => content with
    {
        Items = content.Items.Select(item => item.TreatmentItemId != itemId ? item : item with
        {
            Options = item.Options.Select(option => option.Kind == fresh.Kind ? fresh : option).ToList()
        }).ToList()
    };

    private static byte[]? Signature(string? encoded)
    {
        if (string.IsNullOrWhiteSpace(encoded)) return null;
        var comma = encoded.IndexOf(',', StringComparison.Ordinal);
        if (encoded.StartsWith("data:", StringComparison.Ordinal) && comma > 0) encoded = encoded[(comma + 1)..];
        if (encoded.Length > 700_000) return null;
        try
        {
            var bytes = Convert.FromBase64String(encoded);
            return bytes.Length is > 64 and <= 512_000 && bytes.AsSpan().StartsWith(PngMagic) ? bytes : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
