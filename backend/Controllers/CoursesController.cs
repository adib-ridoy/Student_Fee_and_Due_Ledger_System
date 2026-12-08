using backend.Application.Services;
using backend.Contracts.Courses;
using Microsoft.AspNetCore.Mvc;

namespace backend.Controllers;

/// <summary>Exposes controlled updates to course catalog fees.</summary>
[ApiController]
[Route("courses")]
public sealed class CoursesController(ICatalogService catalogService) : ControllerBase
{
    /// <summary>Changes the course fee used for future student enrollments.</summary>
    [HttpPatch("{courseId:guid}")]
    [ProducesResponseType<CourseResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<CourseResponse>> UpdateFee(
        Guid courseId,
        UpdateCourseFeeRequest request,
        CancellationToken cancellationToken)
    {
        // The service updates only the catalog price; historical enrollment snapshots remain fixed.
        var course = await catalogService.UpdateCourseFeeAsync(
            courseId,
            request,
            cancellationToken);
        return Ok(course);
    }
}
