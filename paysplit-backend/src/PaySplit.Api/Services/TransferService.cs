using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PaySplit.Api.Common;
using PaySplit.Api.Data;
using PaySplit.Api.Domain;
using PaySplit.Api.Integrations.Monnify;
using PaySplit.Api.Options;

namespace PaySplit.Api.Services;

/// <summary>
/// Sends transfers to Monnify and drives them to a final state.
///
/// The "never pay twice" rules:
///  1. Each send uses a ProviderReference. Monnify rejects a reused reference (D05), so a retry with
///     the same reference can never create a second payment.
///  2. If we don't know whether a send worked (timeout, 5xx), we never resend blindly. We ask Monnify
///     for the status of that reference first. Only if Monnify has never heard of it do we send it again.
///  3. A NEW reference (next attempt) is only used after Monnify confirms the previous one FAILED.
///  4. Ledger postings have unique references, so settling or refunding twice is impossible.
///  5. Transfer rows have a concurrency token, so the worker and a webhook can't both change one at once.
/// </summary>
public class TransferService(
    AppDbContext db,
    IMonnifyClient monnify,
    LedgerService ledger,
    SplitService splits,
    NotificationService notifications,
    TimeProvider clock,
    IOptions<SplitOptions> options,
    ILogger<TransferService> logger)
{
    private readonly SplitOptions _o = options.Value;

    /// <summary>One pass of the worker. Returns how many transfers were looked at.</summary>
    public async Task<int> ProcessDueAsync(CancellationToken ct)
    {
        var now = clock.UtcNow();
        var due = await db.Transfers.AsNoTracking()
            .Where(t => t.NextActionAt <= now &&
                        (t.Status == TransferStatus.Pending || t.Status == TransferStatus.Submitting ||
                         t.Status == TransferStatus.Processing || t.Status == TransferStatus.AwaitingAuthorization))
            .OrderBy(t => t.NextActionAt)
            .Select(t => t.Id)
            .Take(25)
            .ToListAsync(ct);

        foreach (var id in due)
        {
            try
            {
                await HandleAsync(id, ct);
            }
            catch (Exception ex) when (ex is DbUpdateConcurrencyException or DuplicatePostingException)
            {
                // Someone else (usually a webhook) moved this transfer on at the same time. Next pass re-reads it.
                logger.LogInformation("Transfer {TransferId} changed concurrently; will re-check", id);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Error processing transfer {TransferId}", id);
            }
            finally
            {
                db.ChangeTracker.Clear();
            }
        }
        return due.Count;
    }

    /// <summary>Webhook entry point: don't trust the payload, just re-check this transfer with Monnify now.</summary>
    public async Task OnProviderEventAsync(string providerReference, CancellationToken ct)
    {
        var transfer = await FindByProviderReferenceAsync(providerReference, ct);
        if (transfer is null)
        {
            logger.LogWarning("Disbursement webhook for unknown reference {Reference}", providerReference);
            return;
        }

        if (!string.Equals(transfer.ProviderReference, providerReference, StringComparison.Ordinal))
        {
            // Event for an older attempt. Older attempts were confirmed failed before we moved on,
            // so a late success here would be a serious anomaly: stop and ask a human.
            var status = await monnify.GetTransferStatusAsync(providerReference, ct);
            if (status is not null && status.Status is "SUCCESS" or "COMPLETED")
            {
                logger.LogCritical("Old attempt {Reference} of transfer {TransferId} reports success. Flagging for review.", providerReference, transfer.Id);
                transfer.Status = TransferStatus.NeedsReview;
                transfer.LastError = $"Earlier attempt {providerReference} reported success after being marked failed.";
                Touch(transfer);
                await db.SaveChangesAsync(ct);
            }
            return;
        }

        await ReconcileAsync(transfer, ct);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Admin: check this transfer with Monnify now instead of waiting for the next worker pass.</summary>
    public async Task RecheckNowAsync(Guid transferId, CancellationToken ct)
    {
        var t = await db.Transfers.SingleOrDefaultAsync(x => x.Id == transferId, ct) ?? throw AppException.NotFound("Transfer");
        if (t.Status is TransferStatus.Succeeded or TransferStatus.Failed or TransferStatus.Reversed)
            throw AppException.Conflict("transfer_final", "This transfer is already final.");
        if (t.Status == TransferStatus.Pending) { t.NextActionAt = clock.UtcNow(); Touch(t); await db.SaveChangesAsync(ct); return; }
        await ReconcileAsync(t, ct);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Admin: close a transfer flagged NeedsReview after checking the Monnify dashboard.
    /// First asks Monnify again; a definite answer from Monnify always wins over the admin's choice.
    /// </summary>
    public async Task ResolveManuallyAsync(Guid transferId, bool succeeded, CancellationToken ct)
    {
        var t = await db.Transfers.SingleOrDefaultAsync(x => x.Id == transferId, ct) ?? throw AppException.NotFound("Transfer");
        if (t.Status != TransferStatus.NeedsReview)
            throw AppException.Conflict("not_in_review", "Only transfers under review can be resolved by hand.");

        var live = await monnify.GetTransferStatusAsync(t.ProviderReference, ct);
        if (live is not null && live.Status is "SUCCESS" or "COMPLETED" && !succeeded)
            throw AppException.Conflict("provider_says_success", "Monnify reports this transfer as successful, so it can't be marked failed.");
        if (live is not null && live.Status is "FAILED" or "REVERSED" or "EXPIRED" && succeeded)
            throw AppException.Conflict("provider_says_failed", "Monnify reports this transfer as failed, so it can't be marked successful.");

        if (succeeded) await SucceedAsync(t, ct);
        else
        {
            // Final: no more attempts. The reserved money goes back to the user.
            t.AttemptNumber = Math.Max(t.AttemptNumber, _o.MaxTransferAttempts);
            t.Status = TransferStatus.Processing; // let AttemptFailedAsync run its final branch
            await AttemptFailedAsync(t, "Marked failed by an admin after review.", newReference: false, ct);
        }
        Touch(t);
        await db.SaveChangesAsync(ct);
    }

    private async Task HandleAsync(Guid id, CancellationToken ct)
    {
        var t = await db.Transfers.SingleAsync(x => x.Id == id, ct);
        switch (t.Status)
        {
            case TransferStatus.Pending:
                await SendAsync(t, ct);
                break;
            case TransferStatus.Submitting: // worker died mid-send: outcome unknown
                t.OutcomeUnknown = true;
                await ReconcileAsync(t, ct);
                await db.SaveChangesAsync(ct);
                break;
            case TransferStatus.Processing:
            case TransferStatus.AwaitingAuthorization:
                await ReconcileAsync(t, ct);
                await db.SaveChangesAsync(ct);
                break;
        }
    }

    private async Task SendAsync(Transfer t, CancellationToken ct)
    {
        var now = clock.UtcNow();

        // Claim it. The concurrency token makes sure only one worker sends it.
        t.Status = TransferStatus.Submitting;
        t.SendCount++;
        t.FirstSubmittedAt ??= now;
        t.NextActionAt = now.AddMinutes(2);
        Touch(t);
        await db.SaveChangesAsync(ct);

        try
        {
            var result = await monnify.InitiateTransferAsync(new MonnifyTransferRequest(
                MoneyFormat.ToNaira(t.Amount), t.ProviderReference, t.Narration,
                t.DestinationBankCode, t.DestinationAccountNumber, t.DestinationAccountName), ct);

            t.OutcomeUnknown = false;
            await ApplyStatusAsync(t, result, ct);
        }
        catch (ProviderException ex) when (ex.OutcomeUnknown)
        {
            // We don't know if Monnify created it. Ask before doing anything else.
            t.Status = TransferStatus.Processing;
            t.OutcomeUnknown = true;
            t.LastError = ex.SafeMessage;
            t.NextActionAt = now.AddMinutes(1);
        }
        catch (ProviderException ex) when (IsDuplicateReference(ex))
        {
            // Monnify already has this reference: it was created earlier. Find out what happened to it.
            t.Status = TransferStatus.Processing;
            t.OutcomeUnknown = true;
            t.LastError = ex.SafeMessage;
            t.NextActionAt = now;
        }
        catch (ProviderException ex) when (ex.ProviderCode == "D07")
        {
            // Monnify's 2-minute duplicate guard (same account, same amount). Not a failure; wait and resend.
            t.Status = TransferStatus.Pending;
            t.LastError = ex.SafeMessage;
            t.NextActionAt = now.AddMinutes(3);
        }
        catch (ProviderException ex)
        {
            // Rejected outright, so nothing was created. Retrying with the SAME reference stays safe.
            await AttemptFailedAsync(t, ex.SafeMessage, newReference: false, ct);
        }

        Touch(t);
        await db.SaveChangesAsync(ct);
    }

    private async Task ReconcileAsync(Transfer t, CancellationToken ct)
    {
        var now = clock.UtcNow();
        t.LastCheckedAt = now;
        Touch(t);

        MonnifyTransferResult? status;
        try
        {
            status = await monnify.GetTransferStatusAsync(t.ProviderReference, ct);
        }
        catch (ProviderException ex)
        {
            t.LastError = ex.SafeMessage;
            t.NextActionAt = now.AddMinutes(2);
            FlagIfStuck(t, now);
            return;
        }

        if (status is null)
        {
            if (t.OutcomeUnknown || t.Status == TransferStatus.Submitting)
            {
                // Monnify never got it. Sending the same reference again is safe.
                logger.LogInformation("Transfer {Reference} unknown to Monnify; resending", t.ProviderReference);
                t.Status = TransferStatus.Pending;
                t.OutcomeUnknown = false;
                t.NextActionAt = now;
            }
            else
            {
                t.NextActionAt = now.AddMinutes(2);
                FlagIfStuck(t, now);
            }
            return;
        }

        t.OutcomeUnknown = false;
        await ApplyStatusAsync(t, status, ct);
    }

    private async Task ApplyStatusAsync(Transfer t, MonnifyTransferResult r, CancellationToken ct)
    {
        var now = clock.UtcNow();
        t.ProviderStatus = r.Status;
        t.ProviderTransactionReference ??= r.TransactionReference;
        if (r.Fee is { } fee) t.ProviderFee = MoneyFormat.ToKobo(Math.Round(fee, 2));

        switch (r.Status)
        {
            case "SUCCESS":
            case "COMPLETED":
                await SucceedAsync(t, ct);
                break;

            case "FAILED":
            case "EXPIRED":
                await AttemptFailedAsync(t, $"Monnify reported {r.Status}.", newReference: true, ct);
                break;

            case "REVERSED":
                if (t.Status == TransferStatus.Succeeded) await ReverseAsync(t, ct);
                else await AttemptFailedAsync(t, "The bank reversed the transfer.", newReference: true, ct);
                break;

            case "PENDING_AUTHORIZATION":
            case "OTP_EMAIL_DISPATCH_FAILED":
                // Merchant 2FA is on. Ask Monnify to disable MFA on the sandbox, or authorise in the dashboard.
                t.Status = TransferStatus.AwaitingAuthorization;
                t.NextActionAt = now.AddMinutes(5);
                FlagIfStuck(t, now);
                break;

            default: // PENDING, IN_PROGRESS, AWAITING_PROCESSING, ...
                t.Status = TransferStatus.Processing;
                t.NextActionAt = now.AddMinutes(1);
                FlagIfStuck(t, now);
                break;
        }
    }

    private async Task SucceedAsync(Transfer t, CancellationToken ct)
    {
        if (t.Status is TransferStatus.Succeeded or TransferStatus.Reversed) return;

        await ledger.MoveAsync(await InTransitIdAsync(t.UserId, ct), SystemAccounts.ExternalPayoutsId, t.Amount,
            $"transfer-settle:{t.Id}", LedgerTransactionType.TransferSettled, t.UserId,
            $"Paid to {t.DestinationAccountName} ({t.DestinationBankName})", ct, splitRunId: t.SplitRunId, transferId: t.Id);

        t.Status = TransferStatus.Succeeded;
        t.CompletedAt = clock.UtcNow();
        t.LastError = null;
        await SetAllocationAsync(t, AllocationStatus.Succeeded, null, ct);
        await notifications.NotifyAsync(t.UserId, NotificationType.TransferSucceeded, "Transfer successful",
            $"{MoneyFormat.Naira(t.Amount)} sent to {t.DestinationAccountName}.", $"/transactions?transfer={t.Id}", email: false, ct: ct);
        if (t.SplitRunId is { } runId) await splits.RefreshRunStatusAsync(runId, ct);
    }

    private async Task AttemptFailedAsync(Transfer t, string reason, bool newReference, CancellationToken ct)
    {
        if (t.Status is TransferStatus.Succeeded or TransferStatus.Failed or TransferStatus.Reversed) return;

        var now = clock.UtcNow();
        t.LastError = reason;

        if (t.AttemptNumber < _o.MaxTransferAttempts)
        {
            t.AttemptNumber++;
            if (newReference) t.ProviderReference = $"{t.Reference}-{t.AttemptNumber}";
            t.Status = TransferStatus.Pending;
            t.OutcomeUnknown = false;
            t.NextActionAt = now.AddMinutes(Math.Pow(2, t.AttemptNumber - 1)); // 2, 4, ... minutes
            logger.LogInformation("Transfer {TransferId} attempt failed ({Reason}); retry {Attempt} at {At}", t.Id, reason, t.AttemptNumber, t.NextActionAt);
            return;
        }

        // Out of attempts: give the money back to the user's collection account.
        await ledger.MoveAsync(await InTransitIdAsync(t.UserId, ct), await CollectionIdAsync(t.UserId, ct), t.Amount,
            $"transfer-refund:{t.Id}", LedgerTransactionType.TransferRefund, t.UserId,
            $"Refund: transfer to {t.DestinationAccountName} failed", ct, splitRunId: t.SplitRunId, transferId: t.Id);

        t.Status = TransferStatus.Failed;
        t.CompletedAt = now;
        await SetAllocationAsync(t, AllocationStatus.Failed, reason, ct);
        await notifications.NotifyAsync(t.UserId, NotificationType.TransferFailed, "Transfer failed",
            $"We couldn't send {MoneyFormat.Naira(t.Amount)} to {t.DestinationAccountName} after {t.AttemptNumber} tries. The money is back in your collection account.",
            $"/transactions?transfer={t.Id}", ct: ct);
        if (t.SplitRunId is { } runId) await splits.RefreshRunStatusAsync(runId, ct);
    }

    private async Task ReverseAsync(Transfer t, CancellationToken ct)
    {
        await ledger.MoveAsync(SystemAccounts.ExternalPayoutsId, await CollectionIdAsync(t.UserId, ct), t.Amount,
            $"transfer-reversal:{t.Id}", LedgerTransactionType.TransferReversal, t.UserId,
            $"Reversed: transfer to {t.DestinationAccountName} came back", ct, splitRunId: t.SplitRunId, transferId: t.Id);

        t.Status = TransferStatus.Reversed;
        t.CompletedAt = clock.UtcNow();
        await SetAllocationAsync(t, AllocationStatus.Failed, "Reversed by the receiving bank.", ct);
        await notifications.NotifyAsync(t.UserId, NotificationType.TransferReversed, "Transfer reversed",
            $"The bank returned {MoneyFormat.Naira(t.Amount)} sent to {t.DestinationAccountName}. It's back in your collection account.",
            $"/transactions?transfer={t.Id}", ct: ct);
    }

    /// <summary>If we still don't know the outcome after a long time, stop and let a human check. Money stays reserved.</summary>
    private void FlagIfStuck(Transfer t, DateTime now)
    {
        if (t.FirstSubmittedAt is null) return;
        if (now - t.FirstSubmittedAt.Value < TimeSpan.FromMinutes(_o.UnknownOutcomeReviewMinutes)) return;
        logger.LogWarning("Transfer {TransferId} has no final result after {Minutes} minutes; flagging for review", t.Id, _o.UnknownOutcomeReviewMinutes);
        t.Status = TransferStatus.NeedsReview;
        t.LastError ??= "No final result from the provider.";
    }

    private async Task SetAllocationAsync(Transfer t, AllocationStatus status, string? note, CancellationToken ct)
    {
        if (t.SplitAllocationId is not { } allocId) return;
        var alloc = await db.SplitAllocations.SingleOrDefaultAsync(a => a.Id == allocId, ct);
        if (alloc is null) return;
        alloc.Status = status;
        if (note is not null) alloc.Note = note;
    }

    private async Task<Transfer?> FindByProviderReferenceAsync(string providerReference, CancellationToken ct)
    {
        var t = await db.Transfers.SingleOrDefaultAsync(x => x.ProviderReference == providerReference, ct);
        if (t is not null) return t;
        // Older attempt: "PST...-1" belongs to transfer "PST...".
        var dash = providerReference.LastIndexOf('-');
        if (dash <= 0) return null;
        var baseRef = providerReference[..dash];
        return await db.Transfers.SingleOrDefaultAsync(x => x.Reference == baseRef, ct);
    }

    private async Task<Guid> InTransitIdAsync(Guid userId, CancellationToken ct) =>
        (await ledger.GetUserAccountAsync(userId, LedgerAccountType.InTransit, ct)).Id;

    private async Task<Guid> CollectionIdAsync(Guid userId, CancellationToken ct) =>
        (await ledger.GetUserAccountAsync(userId, LedgerAccountType.Collection, ct)).Id;

    private static bool IsDuplicateReference(ProviderException ex) =>
        ex.ProviderCode == "D05"
        || ex.SafeMessage.Contains("duplicate", StringComparison.OrdinalIgnoreCase)
        || ex.SafeMessage.Contains("already exist", StringComparison.OrdinalIgnoreCase);

    private static void Touch(Transfer t) => t.Version++;
}
