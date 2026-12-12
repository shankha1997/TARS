using Microsoft.AspNetCore.Mvc;
using Tars.Api.Models;
using Tars.Api.Services;

namespace Tars.Api.Controllers;

[Route("api/usage")]
public sealed class UsageController(UsageTrackingService usage) : ApiControllerBase
{
    [HttpGet("summary")]
    public async Task<ActionResult<UsageSummaryDto>> Summary([FromQuery] int? projectId, [FromQuery] int days = 7, CancellationToken ct = default) =>
        Ok(await usage.GetSummaryAsync(projectId, Math.Clamp(days, 1, 90), ct));
}
