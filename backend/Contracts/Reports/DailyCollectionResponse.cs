namespace backend.Contracts.Reports;

/// <summary>Summarizes one branch's collections and reversals for a Bangladesh calendar day.</summary>
public sealed record DailyCollectionResponse(
    Guid BranchId,
    string BranchName,
    DateOnly Date,
    string TimeZone,
    long GrossReceivedAmount,
    long ReversedAmount,
    long NetCollectionAmount,
    int PaymentCount,
    int ReversalCount,
    IReadOnlyList<CollectionPaymentResponse> Payments,
    IReadOnlyList<CollectionReversalResponse> ReversalEvents);

/// <summary>Describes a payment received during the requested report day.</summary>
public sealed record CollectionPaymentResponse(
    Guid PaymentId,
    string ReceiptNumber,
    long Amount,
    DateTimeOffset ReceivedAtUtc);

/// <summary>Describes a reversal processed during the requested report day.</summary>
public sealed record CollectionReversalResponse(
    Guid PaymentId,
    string ReceiptNumber,
    long Amount,
    DateTimeOffset ReversedAtUtc,
    string Reason);
