using backend.Contracts.Payments;

namespace backend.Application.Services;

/// <summary>Defines payment collection, lookup, and reversal operations.</summary>
public interface IPaymentService
{
    Task<PaymentResponse> CreateAsync(
        Guid studentId,
        Guid collectionBranchId,
        int amount,
        CancellationToken cancellationToken);

    Task<PaymentResponse?> GetAsync(Guid paymentId, CancellationToken cancellationToken);

    Task<PaymentResponse> ReverseAsync(
        Guid paymentId,
        Guid reversalBranchId,
        string reason,
        CancellationToken cancellationToken);
}
