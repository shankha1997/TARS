using Microsoft.AspNetCore.Mvc;
using Tars.Api.Data;
using Tars.Api.Models;
using Tars.Api.Services;

namespace Tars.Api.Controllers;

[Route("api/dashboard")]
public sealed class DashboardController(TicketRepository tickets, GeminiClientService gemini, EmailService mail) : ApiControllerBase
{
    [HttpGet("summary")]
    public async Task<ActionResult<DashboardSummaryDto>> Summary()
    {
        var s = await tickets.GetSummaryAsync();
        s.MockGemini = gemini.IsMock;
        s.MailEnabled = mail.Enabled;
        return s;
    }
}
