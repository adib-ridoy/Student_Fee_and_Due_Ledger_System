using backend.Application.Services;
using backend.Contracts.Programs;
using Microsoft.AspNetCore.Mvc;

namespace backend.Controllers;

/// <summary>Exposes program setup and read-only views of current course fees.</summary>
[ApiController]
[Route("programs")]
public sealed class ProgramsController(ICatalogService catalogService) : ControllerBase
{
    /// <summary>Creates a program with its initial courses and current fees.</summary>
    [HttpPost]
    [ProducesResponseType<ProgramResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ProgramResponse>> Create(
        CreateProgramRequest request,
        CancellationToken cancellationToken)
    {
        var program = await catalogService.CreateProgramAsync(request, cancellationToken);
        return CreatedAtAction(nameof(GetById), new { programId = program.Id }, program);
    }

    /// <summary>Lists programs with their courses and current catalog fees.</summary>
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<ProgramResponse>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<ProgramResponse>>> GetAll(
        CancellationToken cancellationToken)
    {
        return Ok(await catalogService.GetProgramsAsync(cancellationToken));
    }

    /// <summary>Returns one program with its current course catalog.</summary>
    [HttpGet("{programId:guid}", Name = "GetProgramById")]
    [ProducesResponseType<ProgramResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ProgramResponse>> GetById(
        Guid programId,
        CancellationToken cancellationToken)
    {
        var program = await catalogService.GetProgramAsync(programId, cancellationToken);
        return program is null ? NotFound() : Ok(program);
    }
}
