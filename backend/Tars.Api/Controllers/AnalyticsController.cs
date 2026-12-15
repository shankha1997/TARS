using Microsoft.AspNetCore.Mvc;
using Tars.Application.Common;
using Tars.Application.DTOs.Analytics;
using Tars.Application.Interfaces.Services;

namespace Tars.Api.Controllers;

[Route("api/analytics")]
public sealed class AnalyticsController(IAnalyticsService analytics) : ApiControllerBase
{
    [HttpGet]
    public async Task<ActionResult<AnalyticsDto>> Get([FromQuery] int? projectId, [FromQuery] int days = 7, CancellationToken ct = default)
    {
        if (!AnalyticsMath.IsAllowedDays(days)) return BadRequestError("days must be 1, 7, 30 or 90.");
        return Ok(await analytics.GetAsync(days, projectId, ct));
    }
}
