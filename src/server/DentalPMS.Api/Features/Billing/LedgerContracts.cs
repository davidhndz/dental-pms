namespace DentalPMS.Api.Features.Billing;

public sealed record RecordPayment(Guid RequestId, string Amount, PaymentMethod? Method, DateOnly? Date);
public sealed record RecordAdjustment(Guid RequestId, string Amount, LedgerKind? Type, string Reason);
public sealed record ReversePayment(Guid RequestId, string Reason);
public sealed record LedgerEntryResponse(Guid Id, LedgerKind Type, string Amount, string Impact, string Description,
    DateTimeOffset TransactionAt, DateTimeOffset RecordedAt, string RecordedBy, PaymentMethod? PaymentMethod,
    Guid? ReferenceTransactionId, bool CanReverse);
