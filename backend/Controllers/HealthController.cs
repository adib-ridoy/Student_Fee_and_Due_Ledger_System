using backend.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace backend.Controllers;

// Reports whether the API can reach its configured database.
[ApiController]
[Route("health")]
public class HealthController(FeeLedgerDbContext dbContext) : ControllerBase
{
    [HttpGet]
    // Returns readiness only when PostgreSQL accepts a connection.
    public async Task<IActionResult> Get(CancellationToken cancellationToken)
    {
        var canConnect = await dbContext.Database.CanConnectAsync(cancellationToken);

        return canConnect
            ? Ok(new { status = "ok", database = "connected" })
            : StatusCode(StatusCodes.Status503ServiceUnavailable, new
            {
                status = "unavailable",
                database = "disconnected"
            });
    }
}
