using DentalPMS.Api.Features.Patients;
using DentalPMS.Api.Features.Practice;
using DentalPMS.Api.Infrastructure.Persistence;
using DentalPMS.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Recall;

/// <summary>
/// Something a patient comes back for on a schedule: a cleaning every six months, bitewings every year. Completing
/// any of its procedure codes sets the patient's next due date.
/// </summary>
public sealed class RecallType : VersionedRecord
{
    public Guid Id { get; init; }
    public required string Name { get; set; }
    public int IntervalMonths { get; set; }
    /// <summary>Comma-separated procedure codes that count as doing this recall.</summary>
    public string Codes { get; set; } = "";
    /// <summary>The kind of visit to book for it, used to suggest times.</summary>
    public Guid? AppointmentTypeId { get; set; }
    public bool Active { get; set; } = true;
    public int SortOrder { get; set; }

    public IReadOnlyList<string> CodeList => Codes.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

/// <summary>When one patient is next due for one recall type.</summary>
public sealed class PatientRecall : VersionedRecord
{
    public Guid Id { get; init; }
    public Guid PatientId { get; init; }
    public Guid RecallTypeId { get; init; }
    public DateOnly DueOn { get; set; }
    public DateOnly? LastDoneOn { get; set; }
    /// <summary>Paused recalls stay on the patient but leave the recall list, for example while a patient is away.</summary>
    public bool Paused { get; set; }
    public string? Note { get; set; }
}

internal static class RecallMapping
{
    public static void MapRecall(this ModelBuilder builder)
    {
        builder.Entity<RecallType>(entity =>
        {
            entity.ToTable("recall_type", table => table.HasCheckConstraint("ck_recall_interval", "interval_months BETWEEN 1 AND 120"));
            entity.Property(item => item.Id).HasColumnName("id");
            entity.Property(item => item.Name).HasColumnName("name").HasMaxLength(80);
            entity.Property(item => item.IntervalMonths).HasColumnName("interval_months");
            entity.Property(item => item.Codes).HasColumnName("codes").HasMaxLength(200);
            entity.Property(item => item.AppointmentTypeId).HasColumnName("appointment_type_id");
            entity.Property(item => item.Active).HasColumnName("active");
            entity.Property(item => item.SortOrder).HasColumnName("sort_order");
            entity.Ignore(item => item.CodeList);
            entity.HasIndex(item => item.Name).IsUnique();
            entity.HasOne<AppointmentType>().WithMany().HasForeignKey(item => item.AppointmentTypeId).OnDelete(DeleteBehavior.Restrict);
            entity.MapVersion();
        });
        builder.Entity<PatientRecall>(entity =>
        {
            entity.ToTable("patient_recall");
            entity.Property(item => item.Id).HasColumnName("id");
            entity.Property(item => item.PatientId).HasColumnName("patient_id");
            entity.Property(item => item.RecallTypeId).HasColumnName("recall_type_id");
            entity.Property(item => item.DueOn).HasColumnName("due_on");
            entity.Property(item => item.LastDoneOn).HasColumnName("last_done_on");
            entity.Property(item => item.Paused).HasColumnName("paused");
            entity.Property(item => item.Note).HasColumnName("note").HasMaxLength(240);
            entity.HasIndex(item => new { item.PatientId, item.RecallTypeId }).IsUnique();
            entity.HasIndex(item => item.DueOn);
            entity.HasOne<Patient>().WithMany().HasForeignKey(item => item.PatientId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<RecallType>().WithMany().HasForeignKey(item => item.RecallTypeId).OnDelete(DeleteBehavior.Restrict);
            entity.MapVersion();
        });
    }
}

internal static class RecallUpdates
{
    /// <summary>
    /// A procedure was completed: every active recall type that lists its code is now due one interval later.
    /// An older completion entered late never moves a later due date back.
    /// </summary>
    public static async Task ApplyAsync(PmsDbContext database, Guid patientId, string code,
        DateOnly doneOn, Guid actor, DateTimeOffset now, CancellationToken token)
    {
        if (code.Length == 0) return;
        var types = (await database.RecallTypes.Where(item => item.Active && item.Codes.Contains(code)).ToListAsync(token))
            .Where(item => item.CodeList.Contains(code)).ToList();
        foreach (var type in types)
        {
            var recall = await database.PatientRecalls.SingleOrDefaultAsync(item =>
                item.PatientId == patientId && item.RecallTypeId == type.Id, token);
            if (recall is null)
            {
                recall = new PatientRecall { Id = Guid.NewGuid(), PatientId = patientId, RecallTypeId = type.Id };
                recall.Initialize(actor, now);
                database.PatientRecalls.Add(recall);
            }
            else if (recall.LastDoneOn is DateOnly last && last > doneOn)
            {
                continue;
            }
            else
            {
                recall.MarkChanged(actor, now);
            }

            recall.LastDoneOn = doneOn;
            recall.DueOn = doneOn.AddMonths(type.IntervalMonths);
        }
    }
}
