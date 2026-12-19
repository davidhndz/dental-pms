using DentalPMS.Api.Features.Auth;
using DentalPMS.Api.Features.Patients;
using DentalPMS.Api.Features.Treatments;
using Microsoft.EntityFrameworkCore;

namespace DentalPMS.Api.Features.Billing;

internal static class BillingMapping
{
    public static void MapLedger(this ModelBuilder builder)
    {
        builder.Entity<LedgerTransaction>(entity =>
        {
            entity.ToTable("ledger_transaction", table =>
            {
                table.HasCheckConstraint("ck_ledger_amount", "amount > 0");
                table.HasCheckConstraint("ck_ledger_type",
                    "type IN ('ProcedureCharge','Payment','DebitAdjustment','CreditAdjustment','PaymentReversal')");
                table.HasCheckConstraint("ck_ledger_source",
                    "(procedure_id IS NOT NULL) = (type = 'ProcedureCharge') AND " +
                    "(reference_transaction_id IS NOT NULL) = (type = 'PaymentReversal') AND " +
                    "(payment_method IS NOT NULL) = (type = 'Payment')");
            });
            entity.Property(item => item.Id).HasColumnName("id");
            entity.Property(item => item.PatientId).HasColumnName("patient_id");
            entity.Property(item => item.Type).HasColumnName("type").HasConversion<string>().HasMaxLength(24);
            entity.Property(item => item.Amount).HasColumnName("amount").HasPrecision(12, 2);
            entity.Property(item => item.InsuranceEstimate).HasColumnName("insurance_estimate").HasPrecision(12, 2);
            entity.Property(item => item.ProcedureId).HasColumnName("procedure_id");
            entity.Property(item => item.ReferenceTransactionId).HasColumnName("reference_transaction_id");
            entity.Property(item => item.Description).HasColumnName("description").HasMaxLength(240);
            entity.Property(item => item.PaymentMethod).HasColumnName("payment_method").HasConversion<string>().HasMaxLength(16);
            entity.Property(item => item.TransactionAt).HasColumnName("transaction_at");
            entity.Property(item => item.RecordedAt).HasColumnName("recorded_at");
            entity.Property(item => item.RecordedById).HasColumnName("recorded_by_id");
            entity.Property(item => item.RequestId).HasColumnName("request_id");
            entity.Property(item => item.RequestFingerprint).HasColumnName("request_fingerprint").HasMaxLength(64);
            entity.HasIndex(item => item.RequestId).IsUnique();
            entity.HasIndex(item => new { item.PatientId, item.TransactionAt });
            entity.HasIndex(item => item.ProcedureId).IsUnique().HasFilter("type = 'ProcedureCharge'")
                .HasDatabaseName("ux_ledger_procedure_charge");
            entity.HasIndex(item => item.ReferenceTransactionId).IsUnique().HasFilter("type = 'PaymentReversal'")
                .HasDatabaseName("ux_ledger_payment_reversal");
            entity.HasOne<Patient>().WithMany().HasForeignKey(item => item.PatientId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<CompletedProcedure>().WithMany().HasForeignKey(item => item.ProcedureId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<LedgerTransaction>().WithMany().HasForeignKey(item => item.ReferenceTransactionId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(item => item.RecordedBy).WithMany().HasForeignKey(item => item.RecordedById).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
