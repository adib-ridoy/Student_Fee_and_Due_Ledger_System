using backend.Application.Services;
using backend.Contracts.Payments;
using backend.Contracts.Students;
using Microsoft.AspNetCore.Mvc;

namespace backend.Controllers;

// Exposes enrollment, student ledger, and student-scoped payment operations.
[ApiController]
[Route("students")]
public class StudentsController(
    StudentEnrollmentService enrollmentService,
    PaymentService paymentService) : ControllerBase
{
    // Creates an enrollment using current course fees and stores their snapshots.
    [HttpPost]
    public async Task<ActionResult<StudentLedgerResponse>> Create(
        CreateStudentRequest request,
        CancellationToken cancellationToken)
    {
        var student = await enrollmentService.EnrollAsync(request, cancellationToken);
        return CreatedAtAction(nameof(GetById), new { studentId = student.Id }, student);
    }

    // Returns fee snapshots, active paid total, due, and payment audit history.
    [HttpGet("{studentId:guid}", Name = nameof(GetById))]
    public async Task<ActionResult<StudentLedgerResponse>> GetById(
        Guid studentId,
        CancellationToken cancellationToken)
    {
        var student = await enrollmentService.GetLedgerAsync(studentId, cancellationToken);
        return Ok(student);
    }

    // Records a payment only after rechecking due inside a serialized transaction.
    [HttpPost("{studentId:guid}/payments")]
    public async Task<ActionResult<PaymentResponse>> CreatePayment(
        Guid studentId,
        CreatePaymentRequest request,
        CancellationToken cancellationToken)
    {
        var payment = await paymentService.CreateAsync(
            studentId,
            request.Amount,
            cancellationToken);
        return Ok(payment);
    }
}
