using backend.Application.Services;
using backend.Contracts.Payments;
using Microsoft.AspNetCore.Mvc;

namespace backend.Controllers;

// Exposes payment reversal while retaining the original receipt and audit data.
[ApiController]
[Route("payments")]
public class PaymentsController(PaymentService paymentService) : ControllerBase
{
    // Reverses a payment once and requires a reason for the audit record.
    [HttpPost("{paymentId:guid}/reversal")]
    public async Task<ActionResult<PaymentResponse>> Reverse(
        Guid paymentId,
        ReversePaymentRequest request,
        CancellationToken cancellationToken)
    {
        var payment = await paymentService.ReverseAsync(
            paymentId,
            request.Reason,
            cancellationToken);
        return Ok(payment);
    }
}
