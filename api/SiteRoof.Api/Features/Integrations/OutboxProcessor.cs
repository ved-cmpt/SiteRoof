using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SiteRoof.Api.Common;
using SiteRoof.Api.Data;
using SiteRoof.Api.Domain;

namespace SiteRoof.Api.Features.Integrations;

public enum DispatcherState { Starting, Running, Scheduled, Idle, Error, Disabled }

/// <summary>Dispatcher state and last-run information for the integrations health endpoint.</summary>
public sealed class WorkerHeartbeat
{
    public DispatcherState State { get; set; } = DispatcherState.Starting;
    public DateTimeOffset? NextRunAt { get; set; }
    public DateTimeOffset? LastRunAt { get; set; }
    public DateTimeOffset? LastSuccessAt { get; set; }
    public string? LastError { get; set; }
    public int Processed { get; set; }
}

/// <param name="NextDueAt">When the earliest remaining pending (or stale processing) row becomes due; null when the queue is empty.</param>
public sealed record OutboxRunResult(int Claimed, int Succeeded, int Retried, int Failed, DateTimeOffset? NextDueAt);

/// <summary>
/// In-process wake-up signal for the outbox dispatcher. Raised after a transaction that queued outbox work has
/// committed. Signals coalesce: many notifications while the dispatcher is busy cause one extra pass.
/// </summary>
public sealed class OutboxSignal
{
    private readonly SemaphoreSlim _pending = new(0, 1);

    public void Notify()
    {
        try { _pending.Release(); }
        catch (SemaphoreFullException) { /* already signalled */ }
    }

    /// <summary>Waits for a signal, or until <paramref name="timeout"/> elapses (null waits for a signal only).</summary>
    /// <returns>True if a signal arrived, false on timeout.</returns>
    public async Task<bool> WaitAsync(TimeSpan? timeout, TimeProvider time, CancellationToken ct)
    {
        if (timeout is null)
        {
            await _pending.WaitAsync(ct);
            return true;
        }
        if (timeout.Value <= TimeSpan.Zero) return _pending.Wait(0, CancellationToken.None);
        using var timer = new CancellationTokenSource(timeout.Value, time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timer.Token);
        try
        {
            await _pending.WaitAsync(linked.Token);
            return true;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return false;
        }
    }
}

/// <summary>
/// Claims due outbox rows and delivers them to the ERP adapter. Claiming uses
/// <c>UPDATE ... OUTPUT</c> with <c>READPAST, UPDLOCK</c> so two dispatchers never deliver the same
/// row concurrently. Delivery is at-least-once; the idempotency key makes it effectively-once at the ERP.
/// </summary>
public sealed class OutboxProcessor(
    SiteRoofDbContext db,
    IErpClient erp,
    AuditWriter audit,
    TimeProvider time,
    IOptions<OutboxOptions> options,
    WorkerHeartbeat heartbeat,
    ILogger<OutboxProcessor> logger)
{
    public async Task<OutboxRunResult> ProcessDueAsync(CancellationToken ct)
    {
        var opt = options.Value;
        var now = time.GetUtcNow();
        var lockUntil = now.AddSeconds(opt.LockSeconds);
        heartbeat.LastRunAt = now;

        var claimed = await db.Database.SqlQuery<Guid>($"""
            WITH due AS (
                SELECT TOP ({opt.BatchSize}) Id, Status, LockedUntil
                FROM dbo.IntegrationOutbox WITH (ROWLOCK, READPAST, UPDLOCK)
                WHERE (Status = 'Pending' AND NextRetryAt <= {now})
                   OR (Status = 'Processing' AND LockedUntil < {now})
                ORDER BY NextRetryAt
            )
            UPDATE due SET Status = 'Processing', LockedUntil = {lockUntil}
            OUTPUT inserted.Id AS [Value];
            """).ToListAsync(ct);

        int ok = 0, retried = 0, failed = 0;
        foreach (var id in claimed)
        {
            var outcome = await DeliverAsync(id, ct);
            switch (outcome)
            {
                case OutboxStatus.Succeeded: ok++; break;
                case OutboxStatus.Failed: failed++; break;
                default: retried++; break;
            }
            db.ChangeTracker.Clear();
        }

        heartbeat.Processed += claimed.Count;
        if (claimed.Count > 0 && failed == 0 && retried == 0) heartbeat.LastSuccessAt = time.GetUtcNow();
        return new OutboxRunResult(claimed.Count, ok, retried, failed, await NextDueAtAsync(ct));
    }

    /// <summary>Earliest time any row needs attention again: a pending retry, or a processing claim whose lock expires.</summary>
    private async Task<DateTimeOffset?> NextDueAtAsync(CancellationToken ct)
    {
        var all = db.IntegrationOutbox.IgnoreQueryFilters().AsNoTracking();
        var pending = await all.Where(o => o.Status == OutboxStatus.Pending).MinAsync(o => (DateTimeOffset?)o.NextRetryAt, ct);
        var stale = await all.Where(o => o.Status == OutboxStatus.Processing).MinAsync(o => o.LockedUntil, ct);
        return (pending, stale) switch
        {
            ({ } p, { } s) => p < s ? p : s,
            ({ } p, null) => p,
            (null, { } s) => s,
            _ => null,
        };
    }

    private async Task<OutboxStatus> DeliverAsync(Guid id, CancellationToken ct)
    {
        var opt = options.Value;
        var msg = await db.IntegrationOutbox.IgnoreQueryFilters().SingleAsync(o => o.Id == id, ct);
        var mr = await db.MaterialRequests.IgnoreQueryFilters().Include(m => m.WorkOrder)
            .SingleOrDefaultAsync(m => m.Id == msg.AggregateId, ct);

        var result = await erp.SendRequisitionAsync(msg.IdempotencyKey, msg.Payload, ct);
        var now = time.GetUtcNow();
        msg.Attempts++;
        msg.LockedUntil = null;
        var projectId = mr?.WorkOrder?.ProjectId;
        var label = mr is null ? "material request" : $"{mr.Quantity:0.##} {mr.Unit} {mr.ItemName}";

        switch (result)
        {
            case ErpResult.Success s:
                msg.Status = OutboxStatus.Succeeded;
                msg.ExternalReference = s.ExternalReference;
                msg.ProcessedAt = now;
                msg.LastError = null;
                if (mr is not null) mr.ExternalReference = s.ExternalReference;
                audit.Record(msg.TenantId, projectId, "MaterialRequest", msg.AggregateId, AuditActions.ErpAcknowledged,
                    $"ERP acknowledged requisition for {label} as {s.ExternalReference} (attempt {msg.Attempts})",
                    new Dictionary<string, object?> { ["erp"] = "pending" },
                    new Dictionary<string, object?> { ["erp"] = "sent", ["externalReference"] = s.ExternalReference, ["attempts"] = msg.Attempts });
                break;

            case ErpResult.Transient t when msg.Attempts < opt.MaxAttempts:
                var delay = opt.BackoffFor(msg.Attempts, Random.Shared.NextDouble());
                msg.Status = OutboxStatus.Pending;
                msg.LastError = t.Error;
                msg.NextRetryAt = now + delay;
                audit.Record(msg.TenantId, projectId, "MaterialRequest", msg.AggregateId, AuditActions.ErpRetryScheduled,
                    $"ERP returned {t.Error} for {label}; retry {msg.Attempts + 1} of {opt.MaxAttempts} in {delay.TotalSeconds:0}s",
                    after: new Dictionary<string, object?> { ["attempts"] = msg.Attempts, ["error"] = t.Error, ["nextRetryAt"] = msg.NextRetryAt });
                logger.LogWarning("Outbox {OutboxId} attempt {Attempt} failed: {Error}; retrying at {NextRetryAt}", msg.Id, msg.Attempts, t.Error, msg.NextRetryAt);
                break;

            default:
                var error = result switch { ErpResult.Transient t => t.Error, ErpResult.Permanent p => p.Error, _ => "Unknown" };
                msg.Status = OutboxStatus.Failed;
                msg.LastError = error;
                msg.ProcessedAt = now;
                audit.Record(msg.TenantId, projectId, "MaterialRequest", msg.AggregateId, AuditActions.ErpFailed,
                    $"ERP transmission for {label} failed after {Text.Count(msg.Attempts, "attempt")}: {error}",
                    after: new Dictionary<string, object?> { ["attempts"] = msg.Attempts, ["error"] = error });
                logger.LogError("Outbox {OutboxId} failed permanently after {Attempts} attempts: {Error}", msg.Id, msg.Attempts, error);
                heartbeat.LastError = error;
                break;
        }

        await db.SaveChangesAsync(ct);
        return msg.Status;
    }
}

/// <summary>
/// Background service that delivers outbox rows without polling an idle database. It runs one pass at startup
/// (to pick up work left by a previous process), then sleeps until either <see cref="OutboxSignal"/> fires (an
/// approval or manual retry committed) or the earliest scheduled retry is due. With an empty queue it makes no
/// database calls at all until the next signal, so a serverless database can auto-pause.
/// </summary>
public sealed class OutboxDispatcher(
    IServiceScopeFactory scopes,
    OutboxSignal signal,
    TimeProvider time,
    IOptions<OutboxOptions> options,
    WorkerHeartbeat heartbeat,
    ILogger<OutboxDispatcher> logger) : BackgroundService
{
    /// <summary>Lower bound between passes, so a row due "now" never causes a tight loop.</summary>
    private static readonly TimeSpan MinWait = TimeSpan.FromMilliseconds(250);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var opt = options.Value;
        if (!opt.DispatcherEnabled)
        {
            heartbeat.State = DispatcherState.Disabled;
            logger.LogInformation("Outbox dispatcher disabled by configuration");
            return;
        }

        await Task.Yield();
        var errors = 0;
        while (!stoppingToken.IsCancellationRequested)
        {
            TimeSpan? wait;
            try
            {
                heartbeat.State = DispatcherState.Running;
                await using (var scope = scopes.CreateAsyncScope())
                {
                    var result = await scope.ServiceProvider.GetRequiredService<OutboxProcessor>().ProcessDueAsync(stoppingToken);
                    if (result.Claimed > 0)
                    {
                        logger.LogInformation("Outbox run: {Claimed} claimed, {Succeeded} sent, {Retried} retrying, {Failed} failed",
                            result.Claimed, result.Succeeded, result.Retried, result.Failed);
                    }
                    wait = result.NextDueAt is { } due ? Max(due - time.GetUtcNow(), MinWait) : null;
                }
                errors = 0;
                heartbeat.State = wait is null ? DispatcherState.Idle : DispatcherState.Scheduled;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                errors++;
                heartbeat.LastError = ex.Message;
                heartbeat.State = DispatcherState.Error;
                wait = errors >= opt.MaxConsecutiveErrors
                    ? null
                    : TimeSpan.FromSeconds(Math.Min(opt.ErrorDelaySeconds * Math.Pow(2, errors - 1), opt.MaxDelaySeconds));
                logger.LogError(ex, "Outbox dispatcher pass {Failures} failed; {Next}", errors,
                    wait is null ? "waiting for the next signal" : $"retrying in {wait.Value.TotalSeconds:0}s");
            }

            heartbeat.NextRunAt = wait is null ? null : time.GetUtcNow() + wait.Value;
            try
            {
                await signal.WaitAsync(wait, time, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;
}
