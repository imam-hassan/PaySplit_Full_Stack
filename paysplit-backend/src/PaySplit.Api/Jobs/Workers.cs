using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PaySplit.Api.Common;
using PaySplit.Api.Data;
using PaySplit.Api.Domain;
using PaySplit.Api.Integrations.Email;
using PaySplit.Api.Options;
using PaySplit.Api.Services;

namespace PaySplit.Api.Jobs;

/// <summary>Runs a unit of work on a fixed interval, each pass in a fresh DI scope. One bad pass never stops the loop.</summary>
public abstract class IntervalWorker(IServiceScopeFactory scopes, ILogger logger) : BackgroundService
{
    protected abstract TimeSpan Interval { get; }
    protected abstract Task RunOnceAsync(IServiceProvider services, CancellationToken ct);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Let the app finish starting (and migrations run) first.
        await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
        using var timer = new PeriodicTimer(Interval);
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                await RunOnceAsync(scope.ServiceProvider, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "{Worker} pass failed", GetType().Name);
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}

/// <summary>Sends pending transfers and checks on ones in flight.</summary>
public class TransferWorker(IServiceScopeFactory scopes, IOptions<SplitOptions> options, ILogger<TransferWorker> logger)
    : IntervalWorker(scopes, logger)
{
    protected override TimeSpan Interval => TimeSpan.FromSeconds(options.Value.WorkerIntervalSeconds);

    protected override Task RunOnceAsync(IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<TransferService>().ProcessDueAsync(ct);
}

/// <summary>
/// The automatic pay cycle. Every minute it finds pay-ins that haven't been split and are due:
///  - OnPayIn users: any pay-in whose split didn't start at webhook time (provider blip, balance race...).
///  - OnPayDay users: pay-ins waiting for pay day, once pay day arrives (or from an earlier month).
/// Each pay-in has a unique run key, so overlapping with a webhook or the "Run now" button is still safe.
/// </summary>
public class PayCycleScheduler(IServiceScopeFactory scopes, IOptions<SplitOptions> options, TimeProvider clock, ILogger<PayCycleScheduler> logger)
    : IntervalWorker(scopes, logger)
{
    protected override TimeSpan Interval => TimeSpan.FromSeconds(options.Value.SchedulerIntervalSeconds);

    protected override async Task RunOnceAsync(IServiceProvider services, CancellationToken ct)
    {
        var db = services.GetRequiredService<AppDbContext>();
        var now = clock.UtcNow();
        var cycleKey = PayCycle.KeyFor(now);
        var lagosDay = AppTime.ToLagos(now).Day;
        var settleTime = now.AddSeconds(-30); // give the webhook path a head start

        var due = await (
                from p in db.PayIns
                join s in db.SplitSettings on p.UserId equals s.UserId
                where s.AutoRun
                      && p.CreatedAt < settleTime
                      && !db.SplitRuns.Any(r => r.PayInId == p.Id)
                      && (s.TriggerMode == SplitTriggerMode.OnPayIn || s.PayDay <= lagosDay || p.CycleKey != cycleKey)
                orderby p.PaidAt
                select p.Id)
            .Take(50)
            .ToListAsync(ct);

        foreach (var payInId in due)
        {
            using var scope = services.CreateScope();
            var splits = scope.ServiceProvider.GetRequiredService<SplitService>();
            try
            {
                var outcome = await splits.RunForPayInAsync(payInId, SplitTrigger.Schedule, ct);
                logger.LogInformation("Scheduled split for pay-in {PayInId}: {Outcome}", payInId, outcome.Kind);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Scheduled split for pay-in {PayInId} failed; will retry next pass", payInId);
            }
        }
    }
}

/// <summary>In-memory hand-off so the webhook endpoint can answer 200 at once and process just after.</summary>
public class WebhookQueue
{
    private readonly System.Threading.Channels.Channel<Guid> _channel =
        System.Threading.Channels.Channel.CreateBounded<Guid>(new System.Threading.Channels.BoundedChannelOptions(1000)
        {
            FullMode = System.Threading.Channels.BoundedChannelFullMode.DropWrite, // dropped items are picked up by WebhookRetryWorker
        });

    public bool TryEnqueue(Guid eventId) => _channel.Writer.TryWrite(eventId);
    public IAsyncEnumerable<Guid> ReadAllAsync(CancellationToken ct) => _channel.Reader.ReadAllAsync(ct);
}

public class WebhookDispatcher(WebhookQueue queue, IServiceScopeFactory scopes, ILogger<WebhookDispatcher> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var id in queue.ReadAllAsync(stoppingToken))
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<WebhookService>().ProcessAsync(id, stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Webhook {EventId} dispatch failed; retry worker will pick it up", id);
            }
        }
    }
}

/// <summary>Retries webhooks whose processing failed (e.g. Monnify's verify API was briefly down).</summary>
public class WebhookRetryWorker(IServiceScopeFactory scopes, TimeProvider clock, ILogger<WebhookRetryWorker> logger)
    : IntervalWorker(scopes, logger)
{
    private const int MaxAttempts = 10;
    protected override TimeSpan Interval => TimeSpan.FromSeconds(30);

    protected override async Task RunOnceAsync(IServiceProvider services, CancellationToken ct)
    {
        var db = services.GetRequiredService<AppDbContext>();
        var cutoff = clock.UtcNow().AddSeconds(-30);
        var ids = await db.WebhookEvents
            .Where(e => e.ProcessedAt == null && e.Attempts < MaxAttempts && e.ReceivedAt < cutoff)
            .OrderBy(e => e.ReceivedAt)
            .Select(e => e.Id)
            .Take(20)
            .ToListAsync(ct);

        foreach (var id in ids)
        {
            using var scope = services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<WebhookService>().ProcessAsync(id, ct);
        }
    }
}

/// <summary>Sends queued emails with exponential backoff.</summary>
public class EmailWorker(IServiceScopeFactory scopes, TimeProvider clock, ILogger<EmailWorker> logger)
    : IntervalWorker(scopes, logger)
{
    private const int MaxAttempts = 8;
    protected override TimeSpan Interval => TimeSpan.FromSeconds(10);

    protected override async Task RunOnceAsync(IServiceProvider services, CancellationToken ct)
    {
        var db = services.GetRequiredService<AppDbContext>();
        var transport = services.GetRequiredService<IEmailTransport>();
        var now = clock.UtcNow();

        var batch = await db.EmailOutbox
            .Where(e => e.Status == OutboxStatus.Pending && e.NextAttemptAt <= now)
            .OrderBy(e => e.CreatedAt)
            .Take(20)
            .ToListAsync(ct);

        foreach (var email in batch)
        {
            email.Attempts++;
            try
            {
                await transport.SendAsync(email.ToEmail, email.ToName, email.Subject, email.HtmlBody, ct);
                email.Status = OutboxStatus.Sent;
                email.SentAt = clock.UtcNow();
                email.LastError = null;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Email {EmailId} to {To} failed (attempt {Attempt})", email.Id, Masking.Email(email.ToEmail), email.Attempts);
                email.LastError = ex.Message.Length > 500 ? ex.Message[..500] : ex.Message;
                if (email.Attempts >= MaxAttempts) email.Status = OutboxStatus.Failed;
                else email.NextAttemptAt = clock.UtcNow().AddMinutes(Math.Pow(2, email.Attempts));
            }
            await db.SaveChangesAsync(ct);
        }
    }
}
