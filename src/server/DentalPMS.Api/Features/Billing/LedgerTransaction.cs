using DentalPMS.Api.Features.Auth;

namespace DentalPMS.Api.Features.Billing;

public sealed class LedgerTransaction
{
    public Guid Id { get; init; }
    public Guid PatientId { get; init; }
    public LedgerKind Type { get; init; }
    public decimal Amount { get; init; }
    public Guid? ProcedureId { get; init; }
    public Guid? ReferenceTransactionId { get; init; }
    public required string Description { get; init; }
    public PaymentMethod? PaymentMethod { get; init; }
    public DateTimeOffset TransactionAt { get; init; }
    public DateTimeOffset RecordedAt { get; init; }
    public Guid RecordedById { get; init; }
    public StaffMember RecordedBy { get; init; } = null!;
    public Guid RequestId { get; init; }
    public required string RequestFingerprint { get; init; }
}

public enum LedgerKind
{
    ProcedureCharge,
    Payment,
    DebitAdjustment,
    CreditAdjustment,
    PaymentReversal
}

public enum PaymentMethod
{
    Cash,
    Card,
    Check,
    Other
}
