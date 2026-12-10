using System.Globalization;
using backend.Application.Errors;
using backend.Application.Services;
using backend.Contracts.Branches;
using backend.Contracts.Reports;
using Microsoft.AspNetCore.Mvc;

namespace backend.Controllers;

/// <summary>Exposes branch setup, lookup, and daily collection reporting.</summary>
[ApiController]
[Route("branches")]
public sealed class BranchesController(
    ICatalogService catalogService,
    IDailyCollectionService dailyCollectionService,
    IBranchDueReportService branchDueReportService) : ControllerBase
{
    /// <summary>Creates a branch and assigns its next unused two-digit receipt code.</summary>
    [HttpPost]
    [ProducesResponseType<BranchResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<BranchResponse>> Create(
        CreateBranchRequest request,
        CancellationToken cancellationToken)
    {
        var branch = await catalogService.CreateBranchAsync(request, cancellationToken);
        return CreatedAtAction(nameof(GetById), new { branchId = branch.Id }, branch);
    }

    /// <summary>Lists all branches in receipt-code order.</summary>
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<BranchResponse>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<BranchResponse>>> GetAll(
        CancellationToken cancellationToken)
    {
        return Ok(await catalogService.GetBranchesAsync(cancellationToken));
    }

    /// <summary>Returns one branch so clients can follow a branch creation Location header.</summary>
    [HttpGet("{branchId:guid}", Name = "GetBranchById")]
    [ProducesResponseType<BranchResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<BranchResponse>> GetById(
        Guid branchId,
        CancellationToken cancellationToken)
    {
        var branch = await catalogService.GetBranchAsync(branchId, cancellationToken);
        return branch is null ? NotFound() : Ok(branch);
    }

    /// <summary>Reports gross receipts and reversals processed during a Bangladesh calendar day.</summary>
    [HttpGet("{branchId:guid}/collections")]
    [ProducesResponseType<DailyCollectionResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<DailyCollectionResponse>> GetDailyCollection(
        Guid branchId,
        [FromQuery] string? date,
        CancellationToken cancellationToken)
    {
        // Require an exact ISO calendar date to prevent culture-dependent report boundaries.
        if (!DateOnly.TryParseExact(
                date,
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var reportDate))
        {
            throw new LedgerException(
                LedgerErrorCode.InvalidRequest,
                "The date query parameter must use YYYY-MM-DD format.");
        }

        var report = await dailyCollectionService.GetAsync(
            branchId,
            reportDate,
            cancellationToken);
        return Ok(report);
    }

    /// <summary>Reports current outstanding student balances grouped by enrollment program.</summary>
    [HttpGet("{branchId:guid}/due-report")]
    [ProducesResponseType<BranchDueReportResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<BranchDueReportResponse>> GetDueReport(
        Guid branchId,
        CancellationToken cancellationToken)
    {
        var report = await branchDueReportService.GetAsync(branchId, cancellationToken);
        return Ok(report);
    }
}
