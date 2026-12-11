using Tars.Api.Data;
using Tars.Api.Models;
using Tars.Api.Services;

namespace Tars.Api.Workers;

/// Processes InitialTriage and Retest jobs sequentially (one browser run at a time).
public sealed class SupportTriageWorker(TicketJobQueue queue, TicketWorkflowService workflow, TicketRepository tickets, ILogger<SupportTriageWorker> log)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await Task.Yield();
        try
        {
            // Resume work interrupted by a restart.
            foreach (var t in await tickets.GetByStatusAsync(TicketStatus.New, TicketStatus.Analyzing))
                await queue.EnqueueAsync(new TicketJob(t.TicketCode, JobTypes.InitialTriage), ct);
            foreach (var t in await tickets.GetByStatusAsync(TicketStatus.RetestQueued))
                await queue.EnqueueAsync(new TicketJob(t.TicketCode, JobTypes.Retest), ct);
        }
        catch (Exception ex) { log.LogWarning("Could not resume pending tickets on startup: {Msg}", ex.Message); }

        await foreach (var job in queue.ReadAllAsync(ct))
        {
            try { var purged = await tickets.PurgeExpiredReporterTokensAsync(); if (purged > 0) log.LogInformation("Purged {N} expired reporter session(s)", purged); }
            catch (Exception ex) { log.LogWarning("Reporter session purge failed: {Msg}", ex.Message); }
            try
            {
                log.LogInformation("Processing {Job} for {Code}", job.JobType, job.TicketCode);
                if (job.JobType == JobTypes.Retest) await workflow.RetestAsync(job.TicketCode, ct);
                else if (job.JobType == JobTypes.Rerun) await workflow.InitialTriageAsync(job.TicketCode, ct, rerun: true);
                else await workflow.InitialTriageAsync(job.TicketCode, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                log.LogError(ex, "{Job} failed for {Code}", job.JobType, job.TicketCode);
                try { await tickets.SetStatusAsync(job.TicketCode, TicketStatus.Error); } catch { }
            }
        }
    }
}
