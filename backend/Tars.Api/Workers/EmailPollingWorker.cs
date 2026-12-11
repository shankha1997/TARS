using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using Tars.Api.Data;
using Tars.Api.Models;
using Tars.Api.Services;

namespace Tars.Api.Workers;

/// Polls the agent inbox (IMAP) for developer replies when Mail:Enabled=true.
public sealed class EmailPollingWorker(EmailService mail, TicketRepository tickets, TicketWorkflowService workflow,
                                       IOptions<MailOptions> options, ILogger<EmailPollingWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (!mail.Enabled)
        {
            log.LogInformation("IMAP polling disabled (Mail:Enabled=false). Use POST /api/tickets/{{code}}/simulate-dev-reply instead.");
            return;
        }
        var interval = TimeSpan.FromSeconds(Math.Max(5, options.Value.ImapPollIntervalSeconds));
        while (!ct.IsCancellationRequested)
        {
            try
            {
                foreach (var reply in await mail.PollUnreadAsync(ct))
                {
                    var code = Regex.Match(reply.Subject, @"SUP-\d+", RegexOptions.IgnoreCase).Value.ToUpperInvariant();
                    if (string.IsNullOrEmpty(code))
                        code = (await tickets.FindByMessageIdsAsync(reply.References.Split(' ').Prepend(reply.InReplyTo)))?.TicketCode ?? "";
                    if (string.IsNullOrEmpty(code))
                    {
                        log.LogInformation("Ignoring unrelated email from {From}: {Subject}", reply.From, reply.Subject);
                        continue;
                    }
                    if (!await workflow.IsTeamSenderAsync(code, reply.From))
                    {
                        log.LogInformation("Ignoring reply to {Code} from {From}: not a member or lead of the ticket's team", code, reply.From);
                        continue;
                    }
                    await workflow.HandleDevReplyAsync(code, reply.From, reply.Text, ct);
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested) { log.LogWarning("IMAP poll failed: {Msg}", ex.Message); }

            try { await Task.Delay(interval, ct); } catch (OperationCanceledException) { break; }
        }
    }
}
