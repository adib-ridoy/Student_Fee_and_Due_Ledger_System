using backend.Application.Services;
using backend.Contracts.Payments;
using backend.Contracts.Students;
using Microsoft.AspNetCore.Mvc;

namespace backend.Controllers;

// Exposes enrollment, student ledger, and student-scoped payment operations.
[ApiController]
[Route("students")]
public class StudentsController(
    IStudentEnrollmentService enrollmentService,
    IPaymentService paymentService) : ControllerBase
{
    /// <summary>Creates an enrollment using current course fees and stores fee snapshots.</summary>
    [HttpPost]
    [ProducesResponseType<StudentLedgerResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<StudentLedgerResponse>> Create(
        CreateStudentRequest request,
        CancellationToken cancellationToken)
    {
        var student = await enrollmentService.EnrollAsync(request, cancellationToken);
        return CreatedAtAction(nameof(GetById), new { studentId = student.Id }, student);
    }

    /// <summary>Returns fee snapshots, active paid total, due, and payment audit history.</summary>
    [HttpGet("{studentId:guid}", Name = "GetStudentById")]
    [ProducesResponseType<StudentLedgerResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<StudentLedgerResponse>> GetById(
        Guid studentId,
        CancellationToken cancellationToken)
    {
        var student = await enrollmentService.GetLedgerAsync(studentId, cancellationToken);
        return Ok(student);
    }

    /// <summary>Returns a page of students with active paid totals and current due amounts.</summary>
    [HttpGet]
    [ProducesResponseType<StudentListPageResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<StudentListPageResponse>> GetAll(
        CancellationToken cancellationToken,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        [FromQuery] Guid? branchId = null,
        [FromQuery] string? search = null)
    {
        // Keep list responses bounded while letting clients navigate the complete student register.
        var students = await enrollmentService.GetPageAsync(
            page,
            pageSize,
            branchId,
            search,
            cancellationToken);
        return Ok(students);
    }

    /// <summary>Records a payment at the cashier's branch after rechecking the student's due.</summary>
    [HttpPost("{studentId:guid}/payments")]
    [ProducesResponseType<PaymentResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<PaymentResponse>> CreatePayment(
        Guid studentId,
        CreatePaymentRequest request,
        CancellationToken cancellationToken)
    {
        var payment = await paymentService.CreateAsync(
            studentId,
            request.BranchId,
            request.Amount,
            cancellationToken);
        return CreatedAtAction(
            nameof(PaymentsController.GetById),
            "Payments",
            new { paymentId = payment.Id },
            payment);
    }
}
