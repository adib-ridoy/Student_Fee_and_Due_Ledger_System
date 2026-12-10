using backend.Application.Services;
using backend.Contracts.Payments;
using Microsoft.AspNetCore.Mvc;

namespace backend.Controllers;

/// <summary>Exposes payment lookup and reversal while retaining audit information.</summary>
[ApiController]
[Route("payments")]
public class PaymentsController(IPaymentService paymentService) : ControllerBase
{
    /// <summary>Returns one payment receipt and its reversal audit state.</summary>
    [HttpGet("{paymentId:guid}", Name = "GetPaymentById")]
    [ProducesResponseType<PaymentResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PaymentResponse>> GetById(
        Guid paymentId,
        CancellationToken cancellationToken)
    {
        // This resource route also gives payment creation a precise Location header.
        var payment = await paymentService.GetAsync(paymentId, cancellationToken);
        return payment is null ? NotFound() : Ok(payment);
    }

    /// <summary>Reverses a payment once and requires a reason for the audit record.</summary>
    [HttpPost("{paymentId:guid}/reversal")]
    [ProducesResponseType<PaymentResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<PaymentResponse>> Reverse(
        Guid paymentId,
        ReversePaymentRequest request,
        CancellationToken cancellationToken)
    {
        var payment = await paymentService.ReverseAsync(
            paymentId,
            request.BranchId,
            request.Reason,
            cancellationToken);
        return Ok(payment);
    }
}
