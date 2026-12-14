using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PaySplit.Api.Common;
using PaySplit.Api.Data;
using PaySplit.Api.Domain;
using PaySplit.Api.Integrations.Monnify;
using PaySplit.Api.Options;

namespace PaySplit.Api.Services;

public enum WebhookReceipt { Accepted, Duplicate, Rejected }

/// <summary>
/// Monnify webhooks:
///  1. Check the signature (and optional IP allow-list).
///  2. Store the raw event. EventKey is unique, so a resend is recognised and ignored.
///  3. Process it. Never trust amounts or statuses in the payload: always re-check with Monnify's API.
///  4. If processing fails, the event stays unprocessed and the WebhookRetryWorker tries again.
/// </summary>
public class WebhookService(
    AppDbContext db,
    IMonnifyClient monnify,
    PayInService payIns,
    TransferService transfers,
    IOptions<MonnifyOptions> options,
    TimeProvider clock,
    ILogger<WebhookService> logger)
{
    public async Task<(WebhookReceipt Receipt, Guid? EventId)> ReceiveMonnifyAsync(string rawBody, string? signature, string? remoteIp, CancellationToken ct)
    {
        var o = options.Value;
        if (o.WebhookAllowedIps.Length > 0 && (remoteIp is null || !o.WebhookAllowedIps.Contains(remoteIp)))
        {
            logger.LogWarning("Monnify webhook from non-allowed IP {Ip}", remoteIp);
            return (WebhookReceipt.Rejected, null);
        }

        var signatureValid = monnify.VerifyWebhookSignature(rawBody, signature);
        if (!signatureValid && (o.RequireWebhookSignature || !string.IsNullOrEmpty(signature)))
        {
            // A wrong signature is always rejected. A missing one is only allowed in sandbox,
            // where Monnify doesn't sign, and we re-verify everything with the API anyway.
            logger.LogWarning("Monnify webhook with invalid or missing signature rejected");
            return (WebhookReceipt.Rejected, null);
        }

        string eventType, key;
        try
        {
            using var doc = JsonDocument.Parse(rawBody);
            var root = doc.RootElement;
            eventType = MonnifyClient.Str(root, "eventType") ?? "UNKNOWN";
            var data = root.TryGetProperty("eventData", out var d) ? d : default;
            var reference = MonnifyClient.Str(data, "transactionReference") ?? MonnifyClient.Str(data, "reference") ?? Guid.NewGuid().ToString("N");
            // For disbursements, key on our reference + event type; Monnify can send FAILED then REVERSED etc.
            var ourRef = MonnifyClient.Str(data, "reference");
            key = eventType.Contains("DISBURSEMENT") && ourRef is not null ? $"monnify:{eventType}:{ourRef}" : $"monnify:{eventType}:{reference}";
        }
        catch (JsonException)
        {
            logger.LogWarning("Unreadable Monnify webhook body");
            return (WebhookReceipt.Rejected, null);
        }

        var evt = new WebhookEvent
        {
            Id = Guid.NewGuid(),
            Provider = "Monnify",
            EventType = eventType,
            EventKey = key,
            Payload = rawBody,
            SignatureValid = signatureValid,
            ReceivedAt = clock.UtcNow(),
        };
        db.WebhookEvents.Add(evt);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (SplitService.IsUniqueViolation(ex))
        {
            db.ChangeTracker.Clear();
            logger.LogInformation("Duplicate Monnify webhook {Key} ignored", key);
            return (WebhookReceipt.Duplicate, null);
        }

        return (WebhookReceipt.Accepted, evt.Id);
    }

    public async Task ProcessAsync(Guid eventId, CancellationToken ct)
    {
        var evt = await db.WebhookEvents.SingleAsync(e => e.Id == eventId, ct);
        if (evt.ProcessedAt is not null) return;

        evt.Attempts++;
        try
        {
            using var doc = JsonDocument.Parse(evt.Payload);
            var data = doc.RootElement.TryGetProperty("eventData", out var d) ? d : default;

            switch (evt.EventType)
            {
                case "SUCCESSFUL_TRANSACTION":
                    var txRef = MonnifyClient.Str(data, "transactionReference")
                                ?? throw new InvalidOperationException("Collection webhook without transactionReference.");
                    var sender = ReadSender(data);
                    await payIns.HandleCollectionAsync(txRef, sender.Name, sender.Bank, ct);
                    break;

                case "SUCCESSFUL_DISBURSEMENT":
                case "FAILED_DISBURSEMENT":
                case "REVERSED_DISBURSEMENT":
                    var reference = MonnifyClient.Str(data, "reference")
                                    ?? throw new InvalidOperationException("Disbursement webhook without reference.");
                    await transfers.OnProviderEventAsync(reference, ct);
                    break;

                default:
                    logger.LogInformation("Ignoring Monnify event {EventType}", evt.EventType);
                    break;
            }

            // Handlers may have cleared the tracker; reload the event to mark it.
            var fresh = await db.WebhookEvents.SingleAsync(e => e.Id == eventId, ct);
            fresh.ProcessedAt = clock.UtcNow();
            fresh.Attempts = evt.Attempts;
            fresh.LastError = null;
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Processing webhook {EventId} failed (attempt {Attempt})", eventId, evt.Attempts);
            db.ChangeTracker.Clear();
            var fresh = await db.WebhookEvents.SingleAsync(e => e.Id == eventId, ct);
            fresh.Attempts = evt.Attempts;
            fresh.LastError = ex is ProviderException p ? p.SafeMessage : ex.GetType().Name + ": " + ex.Message;
            await db.SaveChangesAsync(ct);
        }
    }

    private static (string? Name, string? Bank) ReadSender(JsonElement data)
    {
        if (data.ValueKind == JsonValueKind.Object &&
            data.TryGetProperty("paymentSourceInformation", out var src) &&
            src.ValueKind == JsonValueKind.Array && src.GetArrayLength() > 0)
        {
            var first = src[0];
            return (MonnifyClient.Str(first, "accountName"), MonnifyClient.Str(first, "bankCode"));
        }
        return (null, null);
    }
}

public class PayInService(
    AppDbContext db,
    IMonnifyClient monnify,
    LedgerService ledger,
    NotificationService notifications,
    SplitService splits,
    TimeProvider clock,
    ILogger<PayInService> logger)
{
    /// <summary>Credit a salary pay-in once, after confirming it with Monnify. Then start the split if the user wants that.</summary>
    public async Task HandleCollectionAsync(string transactionReference, string? senderName, string? senderBank, CancellationToken ct)
    {
        if (await db.PayIns.AnyAsync(p => p.ProviderReference == transactionReference, ct))
            return; // already credited

        var tx = await monnify.GetTransactionAsync(transactionReference, ct)
                 ?? throw new InvalidOperationException($"Monnify has no transaction {transactionReference} yet.");

        if (!string.Equals(tx.PaymentStatus, "PAID", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(tx.PaymentStatus, "OVERPAID", StringComparison.OrdinalIgnoreCase))
        {
            logger.LogInformation("Collection {Reference} has status {Status}; not crediting", transactionReference, tx.PaymentStatus);
            return;
        }
        if (!string.Equals(tx.ProductType, "RESERVED_ACCOUNT", StringComparison.OrdinalIgnoreCase) || tx.ProductReference is null)
        {
            logger.LogInformation("Collection {Reference} is not for a reserved account; ignoring", transactionReference);
            return;
        }
        if (tx.Currency is not null && !string.Equals(tx.Currency, "NGN", StringComparison.OrdinalIgnoreCase))
        {
            logger.LogWarning("Collection {Reference} in unsupported currency {Currency}", transactionReference, tx.Currency);
            return;
        }

        var account = await db.CollectionAccounts.SingleOrDefaultAsync(a => a.AccountReference == tx.ProductReference, ct);
        if (account is null)
        {
            logger.LogWarning("Collection {Reference} for unknown account reference {AccountRef}", transactionReference, tx.ProductReference);
            return;
        }

        var amount = MoneyFormat.ToKobo(Math.Round(tx.AmountPaid, 2));
        if (amount <= 0) return;
        var fee = tx.SettlementAmount is { } settled ? Math.Max(0, amount - MoneyFormat.ToKobo(Math.Round(settled, 2))) : 0;

        await CreditAsync(account, transactionReference, tx.PaymentReference, amount, fee,
            senderName ?? tx.SenderName, senderBank, tx.PaidOn, ct);
    }

    /// <summary>
    /// DEVELOPMENT ONLY. Records a pretend salary payment into the user's collection account, for when the
    /// Monnify simulator can't pay into reserved accounts. It goes through exactly the same ledger and split
    /// code as a real pay-in. References start with "SIM-" so they are easy to spot and clean up.
    /// </summary>
    /// <summary>
    /// Employer "Pay salary" in development: records the salary through the normal pay-in path with the
    /// caller's reference (so the same request can't pay twice). Production uses a real Monnify transfer instead.
    /// </summary>
    public async Task<PayIn> RecordSalaryAsync(Guid userId, long amountKobo, string senderName, string reference, CancellationToken ct)
    {
        var account = await db.CollectionAccounts.SingleOrDefaultAsync(a => a.UserId == userId, ct)
                      ?? throw AppException.NotFound("Collection account");
        await CreditAsync(account, reference, null, amountKobo, 0, senderName, "Payroll (sandbox)", null, ct);
        return await db.PayIns.AsNoTracking().SingleAsync(p => p.ProviderReference == reference, ct);
    }

    public async Task<PayIn> SimulateAsync(Guid userId, long amountKobo, string? senderName, CancellationToken ct)
    {
        var account = await db.CollectionAccounts.SingleOrDefaultAsync(a => a.UserId == userId, ct)
                      ?? throw AppException.NotFound("Collection account");
        var reference = "SIM-" + Guid.NewGuid().ToString("N")[..20].ToUpperInvariant();
        await CreditAsync(account, reference, null, amountKobo, 0,
            string.IsNullOrWhiteSpace(senderName) ? "Test Employer Ltd" : senderName.Trim(), "Sandbox simulation", null, ct);
        return await db.PayIns.AsNoTracking().SingleAsync(p => p.ProviderReference == reference, ct);
    }

    private async Task CreditAsync(CollectionAccount account, string transactionReference, string? paymentReference,
        long amount, long fee, string? senderName, string? senderBank, DateTime? paidOn, CancellationToken ct)
    {
        var now = clock.UtcNow();
        var paidAt = paidOn ?? now;
        var payIn = new PayIn
        {
            Id = Guid.NewGuid(),
            UserId = account.UserId,
            ProviderReference = transactionReference,
            PaymentReference = paymentReference,
            Amount = amount,
            ProviderFee = fee,
            SenderName = senderName,
            SenderBank = senderBank,
            CycleKey = PayCycle.KeyFor(now),
            PaidAt = paidAt,
            CreatedAt = now,
        };

        await using (var dbTx = await db.Database.BeginTransactionAsync(ct))
        {
            db.PayIns.Add(payIn);
            var collection = await ledger.GetUserAccountAsync(account.UserId, LedgerAccountType.Collection, ct);
            await ledger.MoveAsync(SystemAccounts.ExternalInflowId, collection.Id, amount,
                $"payin:{transactionReference}", LedgerTransactionType.PayIn, account.UserId,
                senderName is null ? "Money received" : $"Money received from {senderName}", ct, payInId: payIn.Id);
            await notifications.NotifyAsync(account.UserId, NotificationType.PayInReceived, "Money received",
                $"{MoneyFormat.Naira(amount)} landed in your PaySplit collection account" +
                (payIn.SenderName is null ? "." : $" from {payIn.SenderName}."), "/dashboard", ct: ct);

            try
            {
                await db.SaveChangesAsync(ct);
                await dbTx.CommitAsync(ct);
            }
            catch (DbUpdateException ex) when (SplitService.IsUniqueViolation(ex))
            {
                await dbTx.RollbackAsync(ct);
                db.ChangeTracker.Clear();
                return; // credited by a parallel request
            }
        }

        logger.LogInformation("Credited pay-in {Reference} of {Amount} kobo to {UserId}", transactionReference, amount, account.UserId);

        var settings = await splits.GetSettingsAsync(account.UserId, ct);
        if (settings.AutoRun && settings.TriggerMode == SplitTriggerMode.OnPayIn)
        {
            try
            {
                db.ChangeTracker.Clear();
                await splits.RunForPayInAsync(payIn.Id, SplitTrigger.PayIn, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // The pay-in is safely credited. The scheduler will pick the cycle up again.
                logger.LogWarning(ex, "Auto split after pay-in failed for {UserId}; scheduler will retry", account.UserId);
            }
        }
    }
}
