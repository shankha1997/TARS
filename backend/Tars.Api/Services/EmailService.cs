using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Net.Smtp;
using MailKit.Search;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;
using MimeKit.Utils;
using Tars.Api.Models;

namespace Tars.Api.Services;

public sealed record EmailContent(
    string Headline, string IntroHtml, string? Curl = null, string? ScreenshotPath = null, string? ResponsePreview = null,
    bool DevVerifyButton = false, bool ConfirmButtons = false, string? DetailsHtml = null);

/// Gmail SMTP sender + IMAP reply poller. When Mail:Enabled=false, rendered HTML is written to logs/emails/.
public sealed class EmailService(IOptions<MailOptions> mail, IOptions<AppOptions> app, HmacTokenService hmac,
                                 IWebHostEnvironment env, ILogger<EmailService> log)
{
    private readonly MailOptions _m = mail.Value;
    private readonly AppOptions _app = app.Value;
    private int _warnedIncomplete;

    /// Real sending/polling needs Enabled=true plus an agent mailbox and Gmail App Password; otherwise emails are logged.
    public bool Enabled
    {
        get
        {
            if (!_m.Enabled) return false;
            if (!string.IsNullOrWhiteSpace(_m.AgentEmail) && !string.IsNullOrWhiteSpace(_m.AppPassword)) return true;
            if (Interlocked.Exchange(ref _warnedIncomplete, 1) == 0)
                log.LogWarning("Mail:Enabled=true but Mail:AgentEmail or Mail:AppPassword is empty — emails are logged to logs/emails until both are set.");
            return false;
        }
    }
    private string AgentEmail => string.IsNullOrWhiteSpace(_m.AgentEmail) ? "support-agent@localhost" : _m.AgentEmail;
    private static string E(string? s) => WebUtility.HtmlEncode(s ?? "");

    // ---------------- Send ----------------
    public async Task<string> SendAsync(IEnumerable<string?> to, string subject, SupportTicket t, EmailContent content)
    {
        var recipients = to.Where(e => !string.IsNullOrWhiteSpace(e)).Select(e => e!.Trim())
                           .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (!subject.Contains($"[{t.TicketCode}]")) subject = $"[{t.TicketCode}] {subject}";
        var messageId = MimeUtils.GenerateMessageId("support-agent.local");
        var html = Render(t, content);
        var absShot = string.IsNullOrEmpty(content.ScreenshotPath) ? null
            : Path.Combine(env.WebRootPath ?? Path.Combine(env.ContentRootPath, "wwwroot"), content.ScreenshotPath.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));

        if (!Enabled || recipients.Count == 0)
        {
            var dir = Path.Combine(env.ContentRootPath, "logs", "emails");
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, $"{DateTime.Now:yyyyMMdd_HHmmss_fff}_{t.TicketCode}.html");
            var body = html.Replace("cid:screenshot", string.IsNullOrEmpty(content.ScreenshotPath) ? "" : _app.Api + content.ScreenshotPath);
            var banner = $"<div style=\"font:12px 'JetBrains Mono',Consolas,monospace;background:#FFFBEB;color:#B45309;padding:10px 14px;border:1px dashed #F59E0B;border-radius:8px;margin:0 auto 16px;max-width:680px\">" +
                         $"MAIL DISABLED — LOGGED ONLY<br>From: {E(AgentEmail)}<br>To: {E(recipients.Count == 0 ? "(no recipients configured)" : string.Join(", ", recipients))}" +
                         $"<br>Subject: {E(subject)}<br>Message-ID: &lt;{E(messageId)}&gt;</div>";
            await File.WriteAllTextAsync(file, $"<!doctype html><meta charset=\"utf-8\"><title>{E(subject)}</title><body style=\"background:#F8FAFC;padding:24px\">{banner}{body}</body>");
            log.LogInformation("EMAIL (logged) to {To} | {Subject} | {File}", string.Join(", ", recipients), subject, file);
            return messageId;
        }

        var msg = new MimeMessage();
        msg.From.Add(new MailboxAddress("TARS · Support & QA", AgentEmail));
        foreach (var r in recipients) msg.To.Add(MailboxAddress.Parse(r));
        msg.Subject = subject;
        msg.MessageId = messageId;
        msg.Headers.Add("X-Support-Ticket", t.TicketCode);
        var builder = new BodyBuilder();
        if (absShot != null && File.Exists(absShot)) builder.LinkedResources.Add(absShot).ContentId = "screenshot";
        else html = html.Replace("cid:screenshot", "");
        builder.HtmlBody = html;
        msg.Body = builder.ToMessageBody();

        using var smtp = new SmtpClient();
        await smtp.ConnectAsync(_m.SmtpHost, _m.SmtpPort, SecureSocketOptions.StartTls);
        await smtp.AuthenticateAsync(AgentEmail, _m.AppPassword);
        await smtp.SendAsync(msg);
        await smtp.DisconnectAsync(true);
        log.LogInformation("EMAIL sent to {To} | {Subject}", string.Join(", ", recipients), subject);
        return messageId;
    }

    // ---------------- Template ----------------
    private string Render(SupportTicket t, EmailContent c)
    {
        var sb = new StringBuilder();
        sb.Append("<div style=\"font-family:Inter,Segoe UI,Arial,sans-serif;max-width:680px;margin:0 auto;color:#0F172A;font-size:14px;line-height:1.55\">");
        sb.Append("<div style=\"background:#FFFFFF;border:1px solid #E2E8F0;border-radius:12px;overflow:hidden\">");
        sb.Append($"<div style=\"padding:18px 22px;border-bottom:1px solid #E2E8F0\"><div style=\"font:600 12px 'JetBrains Mono',Consolas,monospace;color:#64748B\">{E(t.TicketCode)} · {E(t.ModuleName ?? "Unmatched module")}</div>" +
                  $"<div style=\"font-size:18px;font-weight:600;margin-top:4px\">{E(c.Headline)}</div></div>");
        sb.Append("<div style=\"padding:20px 22px\">");
        sb.Append($"<p style=\"margin:0 0 14px;color:#475569\">{c.IntroHtml}</p>");

        sb.Append("<table style=\"border-collapse:collapse;width:100%;font-size:13px;margin:8px 0 14px\">");
        void Row(string k, string? v, bool mono = false)
        {
            if (string.IsNullOrWhiteSpace(v)) return;
            var font = mono ? "font-family:'JetBrains Mono',Consolas,monospace;font-size:12px;" : "";
            sb.Append($"<tr><td style=\"padding:5px 0;color:#64748B;width:120px;vertical-align:top\">{k}</td><td style=\"padding:5px 0;{font}\">{E(v)}</td></tr>");
        }
        Row("Page", t.PageUrl ?? t.RoutePath, true);
        Row("Reporter", string.IsNullOrWhiteSpace(t.ReporterEmail) ? null : $"{t.ReporterEmail}{(string.IsNullOrWhiteSpace(t.ReporterRole) ? "" : $" ({t.ReporterRole})")}");
        Row("Triage", t.TriageType == null ? null : $"{t.TriageType} · {t.ActionType}");
        Row("Description", t.Description);
        Row("Developer note", t.DevFixNote);
        sb.Append("</table>");

        if (!string.IsNullOrWhiteSpace(t.ViolatedBrdRule))
            sb.Append($"<div style=\"border:1px solid #FDE68A;background:#FFFBEB;border-radius:8px;padding:12px 14px;margin:12px 0\"><div style=\"font-size:11px;font-weight:600;letter-spacing:.06em;color:#B45309;text-transform:uppercase\">BRD rule</div><div style=\"margin-top:4px\">{E(t.ViolatedBrdRule)}</div></div>");
        if (!string.IsNullOrEmpty(c.DetailsHtml)) sb.Append(c.DetailsHtml);
        if (!string.IsNullOrWhiteSpace(c.Curl))
            sb.Append($"<div style=\"margin:16px 0 6px;font-weight:600\">Reproducible API call</div><pre style=\"background:#0F172A;color:#E2E8F0;padding:14px;border-radius:8px;white-space:pre-wrap;word-break:break-all;font:12px/1.6 'JetBrains Mono',Consolas,monospace;margin:0\">{E(c.Curl)}</pre>");
        if (!string.IsNullOrWhiteSpace(c.ResponsePreview))
            sb.Append($"<div style=\"margin:12px 0 6px;font-weight:600\">Response preview</div><pre style=\"background:#F1F5F9;color:#334155;padding:12px;border-radius:8px;white-space:pre-wrap;word-break:break-all;font:12px/1.5 'JetBrains Mono',Consolas,monospace;margin:0\">{E(c.ResponsePreview)}</pre>");
        if (!string.IsNullOrEmpty(c.ScreenshotPath))
            sb.Append("<div style=\"margin:16px 0 6px;font-weight:600\">Screenshot</div><img src=\"cid:screenshot\" alt=\"screenshot\" style=\"max-width:100%;border:1px solid #E2E8F0;border-radius:8px\">");
        if (c.ConfirmButtons)
            sb.Append($"<div style=\"margin:22px 0 4px\"><a href=\"{hmac.UserConfirmLink(t.TicketCode, "fixed")}\" style=\"display:inline-block;background:#047857;color:#fff;padding:11px 20px;border-radius:8px;text-decoration:none;font-weight:600;margin-right:8px\">Yes, it works</a>" +
                      $"<a href=\"{hmac.UserConfirmLink(t.TicketCode, "broken")}\" style=\"display:inline-block;background:#BE123C;color:#fff;padding:11px 20px;border-radius:8px;text-decoration:none;font-weight:600\">Still broken</a></div>");
        if (c.DevVerifyButton)
            sb.Append($"<div style=\"margin:22px 0 4px\"><a href=\"{hmac.DevVerifyLink(t.TicketCode)}\" style=\"display:inline-block;background:#1E293B;color:#fff;padding:11px 20px;border-radius:8px;text-decoration:none;font-weight:600\">Open developer verification page →</a></div>");
        sb.Append("</div>");
        sb.Append($"<div style=\"padding:14px 22px;border-top:1px solid #E2E8F0;background:#F8FAFC;color:#64748B;font-size:12px\">Keep <b style=\"font-family:'JetBrains Mono',Consolas,monospace\">[{E(t.TicketCode)}]</b> in the subject when replying · <a href=\"{hmac.TrackingLink(t.TicketCode)}\" style=\"color:#2563EB\">View ticket</a></div>");
        sb.Append("</div></div>");
        return sb.ToString();
    }

    // ---------------- IMAP ----------------
    public async Task<List<IncomingReply>> PollUnreadAsync(CancellationToken ct)
    {
        var replies = new List<IncomingReply>();
        using var imap = new ImapClient();
        await imap.ConnectAsync(_m.ImapHost, _m.ImapPort, SecureSocketOptions.SslOnConnect, ct);
        await imap.AuthenticateAsync(AgentEmail, _m.AppPassword, ct);
        var inbox = imap.Inbox;
        await inbox.OpenAsync(FolderAccess.ReadWrite, ct);
        foreach (var uid in await inbox.SearchAsync(SearchQuery.NotSeen, ct))
        {
            var m = await inbox.GetMessageAsync(uid, ct);
            await inbox.StoreAsync(uid, new StoreFlagsRequest(StoreAction.Add, MessageFlags.Seen) { Silent = true }, ct);
            if (IsAutoReply(m)) continue;
            var from = m.From.Mailboxes.FirstOrDefault()?.Address ?? "";
            if (from.Equals(AgentEmail, StringComparison.OrdinalIgnoreCase)) continue;
            var text = m.TextBody ?? Regex.Replace(m.HtmlBody ?? "", "<[^>]+>", " ");
            replies.Add(new IncomingReply(from, m.Subject ?? "", m.InReplyTo, string.Join(" ", m.References), StripQuoted(text)));
        }
        await imap.DisconnectAsync(true, ct);
        return replies;
    }

    private static bool IsAutoReply(MimeMessage m)
    {
        var h = m.Headers;
        var auto = h["Auto-Submitted"];
        if (!string.IsNullOrWhiteSpace(auto) && !auto.Trim().Equals("no", StringComparison.OrdinalIgnoreCase)) return true;
        if (h.Contains("X-Autoreply") || h.Contains("X-Autorespond") || h.Contains("X-Auto-Response-Suppress")) return true;
        var precedence = h["Precedence"]?.Trim().ToLowerInvariant();
        return precedence is "bulk" or "auto_reply" or "junk" or "list";
    }

    private static string StripQuoted(string text)
    {
        var lines = new List<string>();
        foreach (var raw in text.Split('\n'))
        {
            var l = raw.TrimEnd('\r');
            if (l.TrimStart().StartsWith('>') || Regex.IsMatch(l, @"^On .+wrote:\s*$") || l.StartsWith("-----Original Message")) break;
            lines.Add(l);
        }
        return string.Join("\n", lines).Trim();
    }
}
