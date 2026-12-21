using DentalPMS.Api.Features.Presentation;
using DentalPMS.Api.Features.Imaging;
using DentalPMS.Api.Features.Appliances;
using DentalPMS.Api.Features.Auth;
using DentalPMS.Api.Features.Billing;
using DentalPMS.Api.Features.Insurance;
using DentalPMS.Api.Features.Clinical;
using DentalPMS.Api.Features.Manufacturing;
using DentalPMS.Api.Features.Economics;
using DentalPMS.Api.Features.Materials;
using DentalPMS.Api.Features.Notifications;
using DentalPMS.Api.Features.Patients;
using DentalPMS.Api.Features.Practice;
using DentalPMS.Api.Features.Scheduling;
using DentalPMS.Api.Features.Treatments;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Infrastructure.Persistence;

public sealed class PmsDbContext(DbContextOptions<PmsDbContext> options)
    : IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>(options)
{
    public DbSet<StaffMember> Staff => Set<StaffMember>();
    public DbSet<SchedulableResource> Resources => Set<SchedulableResource>();
    public DbSet<PracticeProfile> Practice => Set<PracticeProfile>();
    public DbSet<PracticeHours> PracticeHours => Set<PracticeHours>();
    public DbSet<Provider> Providers => Set<Provider>();
    public DbSet<Operatory> Operatories => Set<Operatory>();
    public DbSet<AppointmentType> AppointmentTypes => Set<AppointmentType>();
    public DbSet<ResourceAvailability> ResourceAvailability => Set<ResourceAvailability>();
    public DbSet<ResourceUnavailability> ResourceUnavailability => Set<ResourceUnavailability>();
    public DbSet<ProcedureCatalogItem> Procedures => Set<ProcedureCatalogItem>();
    public DbSet<FeeSchedule> FeeSchedules => Set<FeeSchedule>();
    public DbSet<FeeScheduleEntry> FeeScheduleEntries => Set<FeeScheduleEntry>();
    public DbSet<Patient> Patients => Set<Patient>();
    public DbSet<MedicalHistoryEntry> MedicalHistory => Set<MedicalHistoryEntry>();
    public DbSet<Appointment> Appointments => Set<Appointment>();
    public DbSet<AppointmentStatusEvent> AppointmentEvents => Set<AppointmentStatusEvent>();
    public DbSet<ResourceReservation> Reservations => Set<ResourceReservation>();
    public DbSet<ToothExamination> ToothExaminations => Set<ToothExamination>();
    public DbSet<ToothFinding> ToothFindings => Set<ToothFinding>();
    public DbSet<TreatmentPlan> TreatmentPlans => Set<TreatmentPlan>();
    public DbSet<TreatmentItem> TreatmentItems => Set<TreatmentItem>();
    public DbSet<TreatmentDecision> TreatmentDecisions => Set<TreatmentDecision>();
    public DbSet<AppointmentTreatment> AppointmentTreatments => Set<AppointmentTreatment>();

    public DbSet<CompletedProcedure> CompletedProcedures => Set<CompletedProcedure>();
    public DbSet<LedgerTransaction> LedgerTransactions => Set<LedgerTransaction>();

    public DbSet<VisitNote> VisitNotes => Set<VisitNote>();
    public DbSet<PerioExam> PerioExams => Set<PerioExam>();
    public DbSet<NoteTemplate> NoteTemplates => Set<NoteTemplate>();
    public DbSet<Features.Labs.OutsideLab> OutsideLabs => Set<Features.Labs.OutsideLab>();
    public DbSet<Features.Labs.LabCase> LabCases => Set<Features.Labs.LabCase>();
    public DbSet<Features.Reports.DayClose> DayCloses => Set<Features.Reports.DayClose>();
    public DbSet<Features.ScanInbox.ScanInboxItem> ScanInboxItems => Set<Features.ScanInbox.ScanInboxItem>();
    public DbSet<Features.Designs.DesignRevision> DesignRevisions => Set<Features.Designs.DesignRevision>();
    public DbSet<Features.Imaging.ClinicalImage> ClinicalImages => Set<Features.Imaging.ClinicalImage>();
    public DbSet<Features.Imaging.ImageAnnotation> ImageAnnotations => Set<Features.Imaging.ImageAnnotation>();
    public DbSet<VisitNoteAddendum> VisitNoteAddenda => Set<VisitNoteAddendum>();

    public DbSet<Printer> Printers => Set<Printer>();
    public DbSet<PostProcessingStation> PostProcessingStations => Set<PostProcessingStation>();
    public DbSet<StaffQualification> StaffQualifications => Set<StaffQualification>();
    public DbSet<FabricationRequirement> FabricationRequirements => Set<FabricationRequirement>();
    public DbSet<PrintJob> PrintJobs => Set<PrintJob>();
    public DbSet<ApplianceProfile> ApplianceProfiles => Set<ApplianceProfile>();
    public DbSet<PatientScan> PatientScans => Set<PatientScan>();
    public DbSet<ProductionCostSettings> CostSettings => Set<ProductionCostSettings>();
    public DbSet<StaffNotification> Notifications => Set<StaffNotification>();
    public DbSet<ScheduleChange> ScheduleChanges => Set<ScheduleChange>();
    public DbSet<ResinType> ResinTypes => Set<ResinType>();
    public DbSet<ResinLot> ResinLots => Set<ResinLot>();
    public DbSet<PrinterEvent> PrinterEvents => Set<PrinterEvent>();
    public DbSet<ProductionTask> ProductionTasks => Set<ProductionTask>();
    public DbSet<ScanMarker> ScanMarkers => Set<ScanMarker>();
    public DbSet<InsuranceCarrier> InsuranceCarriers => Set<InsuranceCarrier>();
    public DbSet<PaymentPlan> PaymentPlans => Set<PaymentPlan>();
    public DbSet<Features.Audit.AuditEvent> AuditEvents => Set<Features.Audit.AuditEvent>();
    public DbSet<Features.Messaging.PatientMessage> PatientMessages => Set<Features.Messaging.PatientMessage>();
    public DbSet<Features.Messaging.ContactPreference> ContactPreferences => Set<Features.Messaging.ContactPreference>();
    public DbSet<Features.Intake.VisitLink> VisitLinks => Set<Features.Intake.VisitLink>();
    public DbSet<Features.Intake.IntakeSubmission> IntakeSubmissions => Set<Features.Intake.IntakeSubmission>();
    public DbSet<Features.Claims.InsuranceClaim> InsuranceClaims => Set<Features.Claims.InsuranceClaim>();
    public DbSet<Features.Claims.ClaimLine> ClaimLines => Set<Features.Claims.ClaimLine>();
    public DbSet<Features.Claims.EligibilityCheck> EligibilityChecks => Set<Features.Claims.EligibilityCheck>();
    public DbSet<Features.Claims.ChargeSettlement> ChargeSettlements => Set<Features.Claims.ChargeSettlement>();
    public DbSet<Features.Payments.CardPayment> CardPayments => Set<Features.Payments.CardPayment>();
    public DbSet<Features.Recall.RecallType> RecallTypes => Set<Features.Recall.RecallType>();
    public DbSet<Features.Recall.PatientRecall> PatientRecalls => Set<Features.Recall.PatientRecall>();
    public DbSet<InsurancePlan> InsurancePlans => Set<InsurancePlan>();
    public DbSet<PatientCoverage> PatientCoverages => Set<PatientCoverage>();
    public DbSet<CasePresentation> CasePresentations => Set<CasePresentation>();
    public DbSet<AgentRun> AgentRuns => Set<AgentRun>();
    public DbSet<Features.Agents.AgentProposal> AgentProposals => Set<Features.Agents.AgentProposal>();
    public DbSet<Features.Agents.AgentTrigger> AgentTriggers => Set<Features.Agents.AgentTrigger>();
    public DbSet<Features.Segmentation.ScanSegmentationResult> ScanSegmentations => Set<Features.Segmentation.ScanSegmentationResult>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.Entity<SchedulableResource>(entity =>
        {
            entity.ToTable("schedulable_resource", table =>
                table.HasCheckConstraint("ck_schedulable_resource_type", "type IN ('Staff', 'Patient', 'Operatory', 'Printer', 'PostProcessingStation')"));
            entity.Property(resource => resource.Id).HasColumnName("id");
            entity.Property(resource => resource.Type).HasColumnName("type").HasMaxLength(32);
            entity.Property(resource => resource.Active).HasColumnName("active");
        });
        builder.Entity<StaffMember>(entity =>
        {
            entity.ToTable("staff");
            entity.Property(staff => staff.Id).HasColumnName("id");
            entity.Property(staff => staff.IdentityUserId).HasColumnName("identity_user_id");
            entity.Property(staff => staff.ResourceId).HasColumnName("resource_id");
            entity.Property(staff => staff.Name).HasColumnName("name").HasMaxLength(200);
            entity.Property(staff => staff.Active).HasColumnName("active");
            entity.MapVersion();

            entity.HasOne<ApplicationUser>().WithOne().HasForeignKey<StaffMember>(staff => staff.IdentityUserId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<SchedulableResource>().WithOne().HasForeignKey<StaffMember>(staff => staff.ResourceId)
                .OnDelete(DeleteBehavior.Restrict);
        });
        builder.MapPractice();
        builder.MapAvailability();
        builder.MapAppointments();
        builder.MapProcedures();
        builder.MapFeeSchedules();
        builder.MapPatients();
        builder.MapChart();
        builder.MapVisitNotes();
        builder.MapPerio();
        Features.Imaging.ClinicalImageMapping.MapClinicalImages(builder);
        builder.MapNoteTemplates();
        Features.Labs.LabMapping.MapLabs(builder);
        Features.Reports.DayCloseMapping.MapDayClose(builder);
        Features.ScanInbox.ScanInboxMapping.MapScanInbox(builder);
        Features.Designs.DesignMapping.MapDesigns(builder);
        builder.MapTreatmentPlans();
        builder.MapCompletedProcedures();
        builder.MapLedger();
        builder.MapProduction();
        builder.MapAppliances();
        builder.MapMaterials();
        builder.MapNotifications();
        builder.MapEconomics();
        builder.MapScheduleChanges();
        builder.MapImaging();
        builder.MapInsurance();
        builder.MapPaymentPlans();
        Features.Audit.AuditMapping.MapAudit(builder);
        Features.Messaging.MessagingMapping.MapMessaging(builder);
        Features.Intake.IntakeMapping.MapIntake(builder);
        Features.Claims.ClaimMapping.MapClaims(builder);
        Features.Payments.PaymentMapping.MapPayments(builder);
        Features.Recall.RecallMapping.MapRecall(builder);
        builder.MapPresentations();
        Features.Agents.AgentMapping.MapAgents(builder);
        Features.Segmentation.SegmentationMapping.MapSegmentation(builder);
    }
}
