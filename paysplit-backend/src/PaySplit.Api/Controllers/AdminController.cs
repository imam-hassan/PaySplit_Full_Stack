using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PaySplit.Api.Common;
using PaySplit.Api.Contracts;
using PaySplit.Api.Data;
using PaySplit.Api.Domain;
using PaySplit.Api.Jobs;
using PaySplit.Api.Services;

namespace PaySplit.Api.Controllers;

/// <summary>
/// Admin area from the Figma: overview, manage users, transfers needing attention, ledger health, webhooks.
/// Admins can look and can freeze accounts or resolve stuck transfers. They can never move money directly.
/// Every action is written to the admin audit log.
/// </summary>
[ApiController]
[Authorize(Policy = "Admin")]
[Route("api/admin")]
public class AdminController(
    AppDbContext db,
    LedgerService ledger,
    InsightsService insights,
    SplitService splits,
    TransferService transfers,
    WebhookQueue webhookQueue,
    NotificationService notifications,
    TokenService tokens,
    TimeProvider clock) : ControllerBase
{
    // ---------- Overview ----------

    [HttpGet("overview")]
    public async Task<ActionResult<AdminOverviewDto>> Overview([FromQuery] int months = 6, CancellationToken ct = default)
    {
        months = Math.Clamp(months, 1, 24);
        var now = clock.UtcNow();
        var cycleKey = PayCycle.KeyFor(now);
        var monthStartUtc = AppTime.LagosToUtc(DateOnly.ParseExact(cycleKey + "-01", "yyyy-MM-dd").ToDateTime(TimeOnly.MinValue));

        var users = db.Users.AsNoTracking();
        var balances = await db.LedgerAccounts.AsNoTracking().Where(a => a.UserId != null)
            .GroupBy(a => a.Type).Select(g => new { Type = g.Key, Total = g.Sum(a => a.Balance) })
            .ToDictionaryAsync(x => x.Type, x => x.Total, ct);
        var transferCounts = await db.Transfers.AsNoTracking()
            .GroupBy(t => t.Status).Select(g => new { Status = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Status, x => x.Count, ct);

        var today = DateOnly.FromDateTime(AppTime.ToLagos(now));
        var from = new DateOnly(today.Year, today.Month, 1).AddMonths(-(months - 1));
        var analytics = await insights.AnalyticsAsync(null, from, today, "month", ct);

        var recent = await db.LedgerTransactions.AsNoTracking()
            .Where(t => t.UserId != null && t.Type != LedgerTransactionType.TransferSettled)
            .OrderByDescending(t => t.CreatedAt).Take(10).ToListAsync(ct);

        return new AdminOverviewDto(
            await users.CountAsync(ct),
            await users.CountAsync(u => u.KycStatus == KycStatus.Verified, ct),
            await users.CountAsync(u => u.IsFrozen, ct),
            await users.CountAsync(u => u.CreatedAt >= monthStartUtc, ct),
            await db.PayIns.SumAsync(p => (long?)p.Amount, ct) ?? 0,
            await db.Transfers.Where(t => t.Status == TransferStatus.Succeeded).SumAsync(t => (long?)t.Amount, ct) ?? 0,
            balances.GetValueOrDefault(LedgerAccountType.Savings),
            balances.GetValueOrDefault(LedgerAccountType.Collection),
            balances.GetValueOrDefault(LedgerAccountType.InTransit),
            transferCounts.GetValueOrDefault(TransferStatus.Pending) + transferCounts.GetValueOrDefault(TransferStatus.Submitting)
                + transferCounts.GetValueOrDefault(TransferStatus.Processing) + transferCounts.GetValueOrDefault(TransferStatus.AwaitingAuthorization),
            transferCounts.GetValueOrDefault(TransferStatus.Failed),
            transferCounts.GetValueOrDefault(TransferStatus.NeedsReview),
            await db.WebhookEvents.CountAsync(e => e.ProcessedAt == null, ct),
            (await ledger.AuditAsync(ct)).IsHealthy,
            analytics.Series,
            await ActivityRowsAsync(recent, ct));
    }

    // ---------- Users ----------

    /// <summary>Search by name, email, phone or account number. Filter by kyc=Verified|NotStarted|Failed and frozen=true|false.</summary>
    [HttpGet("users")]
    public async Task<ActionResult<PagedResult<AdminUserRowDto>>> Users([FromQuery] string? search, [FromQuery] KycStatus? kyc,
        [FromQuery] bool? frozen, [FromQuery] int? page, [FromQuery] int? pageSize, CancellationToken ct)
    {
        var (p, size) = Paging.Normalize(page, pageSize);
        var q = db.Users.AsNoTracking().AsQueryable();
        if (kyc is { } k) q = q.Where(u => u.KycStatus == k);
        if (frozen is { } f) q = q.Where(u => u.IsFrozen == f);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLower();
            q = q.Where(u => u.Email!.ToLower().Contains(term)
                             || (u.FirstName + " " + u.LastName).ToLower().Contains(term)
                             || (u.PhoneNumber != null && u.PhoneNumber.Contains(term))
                             || db.CollectionAccounts.Any(a => a.UserId == u.Id && a.AccountNumber.Contains(term)));
        }

        var total = await q.CountAsync(ct);
        var page1 = await q.OrderByDescending(u => u.CreatedAt).Skip((p - 1) * size).Take(size).ToListAsync(ct);
        return new PagedResult<AdminUserRowDto>(await RowsAsync(page1, ct), p, size, total);
    }

    [HttpGet("users/{id:guid}")]
    public async Task<ActionResult<AdminUserDetailDto>> UserDetail(Guid id, CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == id, ct) ?? throw AppException.NotFound("User");
        var row = (await RowsAsync([user], ct))[0];
        var account = await db.CollectionAccounts.AsNoTracking().SingleOrDefaultAsync(a => a.UserId == id, ct);
        var inTransit = await ledger.GetUserAccountAsync(id, LedgerAccountType.InTransit, ct);

        var kycLatest = await db.KycVerifications.AsNoTracking().Where(k => k.UserId == id).OrderByDescending(k => k.CreatedAt).FirstOrDefaultAsync(ct);
        var kycVerified = await db.KycVerifications.AsNoTracking().Where(k => k.UserId == id && k.Status == KycStatus.Verified)
            .OrderByDescending(k => k.CreatedAt).FirstOrDefaultAsync(ct);
        var shown = kycVerified ?? kycLatest;
        var kyc = new KycStatusDto(user.KycStatus, shown?.IdType, shown?.IdNumberMasked, user.KycVerifiedAt,
            kycLatest?.Status == KycStatus.Failed ? kycLatest.FailureReason : null, 0);

        var wallets = await db.SavingsWallets.AsNoTracking().Include(w => w.LedgerAccount).Where(w => w.UserId == id).ToListAsync(ct);
        var bens = await db.Beneficiaries.AsNoTracking().Where(b => b.UserId == id && !b.IsDeleted).ToListAsync(ct);
        var benTotals = await db.Transfers.AsNoTracking().Where(t => t.UserId == id && t.Status == TransferStatus.Succeeded && t.BeneficiaryId != null)
            .GroupBy(t => t.BeneficiaryId!.Value).Select(g => new { Id = g.Key, Total = g.Sum(t => t.Amount) })
            .ToDictionaryAsync(x => x.Id, x => x.Total, ct);
        var rules = await db.SplitRules.AsNoTracking().Include(r => r.Beneficiary).Include(r => r.SavingsWallet)
            .Where(r => r.UserId == id).OrderBy(r => r.Priority).ToListAsync(ct);
        var used = await splits.AllocatedThisMonthAsync(id, PayCycle.KeyFor(clock.UtcNow()), ct);
        var runs = await db.SplitRuns.AsNoTracking().Include(r => r.Allocations).Where(r => r.UserId == id)
            .OrderByDescending(r => r.CreatedAt).Take(10).ToListAsync(ct);
        var txns = await db.LedgerTransactions.AsNoTracking()
            .Where(t => t.UserId == id && t.Type != LedgerTransactionType.TransferSettled)
            .OrderByDescending(t => t.CreatedAt).Take(20).ToListAsync(ct);

        return new AdminUserDetailDto(
            row, user.LegalName, user.FrozenReason, user.FrozenAt, kyc, account?.ToDto(), inTransit.Balance,
            wallets.Select(w => w.ToDto()).ToList(),
            bens.Select(b => new BeneficiaryDto(b.Id, b.Nickname, b.AccountName, Masking.Last4(b.AccountNumber), b.BankCode, b.BankName,
                rules.Count(r => r.BeneficiaryId == b.Id && r.IsActive), benTotals.GetValueOrDefault(b.Id), b.CreatedAt)).ToList(),
            rules.Select(r => r.ToDto(used.GetValueOrDefault(r.Id))).ToList(),
            runs.Select(r => r.ToSummary()).ToList(),
            await insights.MapTransactionsAsync(txns, ct),
            await db.PayIns.Where(x => x.UserId == id).SumAsync(x => (long?)x.Amount, ct) ?? 0,
            benTotals.Values.Sum());
    }

    /// <summary>Freeze: the user is signed out everywhere, can't sign in, and no splits run. Money already sent isn't affected.</summary>
    [HttpPost("users/{id:guid}/freeze")]
    public async Task<IActionResult> Freeze(Guid id, FreezeUserRequest req, CancellationToken ct)
    {
        var user = await db.Users.SingleOrDefaultAsync(u => u.Id == id, ct) ?? throw AppException.NotFound("User");
        if (user.Id == User.GetUserId()) throw AppException.BadRequest("cannot_freeze_self", "You can't freeze your own account.");
        if (user.IsFrozen) return NoContent();

        user.IsFrozen = true;
        user.FrozenReason = req.Reason.Trim();
        user.FrozenAt = clock.UtcNow();
        user.SecurityStamp = Guid.NewGuid().ToString("N"); // kills existing access tokens
        await notifications.NotifyAsync(id, NotificationType.AccountFrozen, "Your account is on hold",
            "We've paused your PaySplit account. Please contact support to find out more.", ct: ct);
        Audit("user.freeze", "User", id, req.Reason);
        await db.SaveChangesAsync(ct);
        await tokens.RevokeAllAsync(id, ct);
        return NoContent();
    }

    [HttpPost("users/{id:guid}/unfreeze")]
    public async Task<IActionResult> Unfreeze(Guid id, CancellationToken ct)
    {
        var user = await db.Users.SingleOrDefaultAsync(u => u.Id == id, ct) ?? throw AppException.NotFound("User");
        if (!user.IsFrozen) return NoContent();
        user.IsFrozen = false;
        user.FrozenReason = null;
        user.FrozenAt = null;
        await notifications.NotifyAsync(id, NotificationType.AccountUnfrozen, "Your account is active again",
            "Your PaySplit account is active again. Any salary waiting will be split as usual.", ct: ct);
        Audit("user.unfreeze", "User", id, null);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    // ---------- Transfers ----------

    /// <summary>status=NeedsReview|Failed|Processing|... ; default shows everything not yet successful.</summary>
    [HttpGet("transfers")]
    public async Task<ActionResult<PagedResult<AdminTransferDto>>> Transfers([FromQuery] TransferStatus? status,
        [FromQuery] int? page, [FromQuery] int? pageSize, CancellationToken ct)
    {
        var (p, size) = Paging.Normalize(page, pageSize);
        var q = db.Transfers.AsNoTracking().AsQueryable();
        q = status is { } s ? q.Where(t => t.Status == s) : q.Where(t => t.Status != TransferStatus.Succeeded);
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(t => t.CreatedAt).Skip((p - 1) * size).Take(size).ToListAsync(ct);
        var names = await NamesAsync(items.Select(t => t.UserId), ct);
        return new PagedResult<AdminTransferDto>(items.Select(t => new AdminTransferDto(t.ToDto(), t.UserId, names.GetValueOrDefault(t.UserId, "?"),
            t.ProviderReference, t.ProviderStatus, t.SendCount, t.NextActionAt, t.LastCheckedAt)).ToList(), p, size, total);
    }

    [HttpPost("transfers/{id:guid}/recheck")]
    public async Task<IActionResult> Recheck(Guid id, CancellationToken ct)
    {
        await transfers.RecheckNowAsync(id, ct);
        Audit("transfer.recheck", "Transfer", id, null);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    /// <summary>Close a transfer under review once you've checked the Monnify dashboard. Monnify's own answer always wins.</summary>
    [HttpPost("transfers/{id:guid}/resolve")]
    public async Task<IActionResult> Resolve(Guid id, ResolveTransferRequest req, CancellationToken ct)
    {
        var succeeded = req.Outcome.Trim().ToLowerInvariant() switch
        {
            "succeeded" or "success" => true,
            "failed" => false,
            _ => throw AppException.BadRequest("invalid_outcome", "Outcome must be Succeeded or Failed."),
        };
        await transfers.ResolveManuallyAsync(id, succeeded, ct);
        Audit("transfer.resolve", "Transfer", id, $"{(succeeded ? "Succeeded" : "Failed")}: {req.Note}");
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    // ---------- System health ----------

    /// <summary>Proves the books balance: every cached balance equals its entries, and the whole ledger sums to zero.</summary>
    [HttpGet("ledger/audit")]
    public async Task<ActionResult<LedgerAudit>> LedgerHealth(CancellationToken ct) => await ledger.AuditAsync(ct);

    [HttpGet("webhooks")]
    public async Task<ActionResult<PagedResult<AdminWebhookDto>>> Webhooks([FromQuery] bool unprocessedOnly, [FromQuery] int? page,
        [FromQuery] int? pageSize, CancellationToken ct)
    {
        var (p, size) = Paging.Normalize(page, pageSize);
        var q = db.WebhookEvents.AsNoTracking().Where(e => !unprocessedOnly || e.ProcessedAt == null);
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(e => e.ReceivedAt).Skip((p - 1) * size).Take(size)
            .Select(e => new AdminWebhookDto(e.Id, e.Provider, e.EventType, e.EventKey, e.SignatureValid, e.ReceivedAt, e.ProcessedAt, e.Attempts, e.LastError))
            .ToListAsync(ct);
        return new PagedResult<AdminWebhookDto>(items, p, size, total);
    }

    [HttpPost("webhooks/{id:guid}/retry")]
    public async Task<IActionResult> RetryWebhook(Guid id, CancellationToken ct)
    {
        var evt = await db.WebhookEvents.SingleOrDefaultAsync(e => e.Id == id, ct) ?? throw AppException.NotFound("Webhook");
        if (evt.ProcessedAt is not null) throw AppException.Conflict("already_processed", "This webhook was already processed.");
        evt.Attempts = 0;
        Audit("webhook.retry", "Webhook", id, evt.EventKey);
        await db.SaveChangesAsync(ct);
        webhookQueue.TryEnqueue(id);
        return Accepted();
    }

    [HttpGet("audit-log")]
    public async Task<ActionResult<PagedResult<AdminAuditDto>>> AuditLog([FromQuery] int? page, [FromQuery] int? pageSize, CancellationToken ct)
    {
        var (p, size) = Paging.Normalize(page, pageSize);
        var total = await db.AdminAuditLogs.CountAsync(ct);
        var items = await db.AdminAuditLogs.AsNoTracking().OrderByDescending(a => a.CreatedAt).Skip((p - 1) * size).Take(size)
            .Select(a => new AdminAuditDto(a.Id, a.AdminEmail, a.Action, a.TargetType, a.TargetId, a.Details, a.CreatedAt))
            .ToListAsync(ct);
        return new PagedResult<AdminAuditDto>(items, p, size, total);
    }

    // ---------- helpers ----------

    private void Audit(string action, string targetType, Guid? targetId, string? details) =>
        db.AdminAuditLogs.Add(new AdminAuditLog
        {
            Id = Guid.NewGuid(),
            AdminUserId = User.GetUserId(),
            AdminEmail = User.FindFirst("email")?.Value ?? "",
            Action = action,
            TargetType = targetType,
            TargetId = targetId,
            Details = details is { Length: > 1000 } ? details[..1000] : details,
            CreatedAt = clock.UtcNow(),
        });

    private async Task<List<AdminUserRowDto>> RowsAsync(List<AppUser> users, CancellationToken ct)
    {
        var ids = users.Select(u => u.Id).ToList();
        var accounts = await db.CollectionAccounts.AsNoTracking().Where(a => ids.Contains(a.UserId)).ToDictionaryAsync(a => a.UserId, a => a.AccountNumber, ct);
        var balances = await db.LedgerAccounts.AsNoTracking()
            .Where(a => a.UserId != null && ids.Contains(a.UserId.Value) && (a.Type == LedgerAccountType.Collection || a.Type == LedgerAccountType.Savings))
            .Select(a => new { UserId = a.UserId!.Value, a.Type, a.Balance })
            .ToListAsync(ct);
        var ruleCounts = await db.SplitRules.AsNoTracking().Where(r => ids.Contains(r.UserId) && r.IsActive)
            .GroupBy(r => r.UserId).Select(g => new { UserId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.UserId, x => x.Count, ct);

        return users.Select(u => new AdminUserRowDto(u.Id, u.FullName, u.Email ?? "", u.PhoneNumber, u.KycStatus, u.IsFrozen,
            accounts.GetValueOrDefault(u.Id),
            balances.Where(b => b.UserId == u.Id && b.Type == LedgerAccountType.Collection).Sum(b => b.Balance),
            balances.Where(b => b.UserId == u.Id && b.Type == LedgerAccountType.Savings).Sum(b => b.Balance),
            ruleCounts.GetValueOrDefault(u.Id), u.CreatedAt, u.LastLoginAt)).ToList();
    }

    private async Task<Dictionary<Guid, string>> NamesAsync(IEnumerable<Guid> userIds, CancellationToken ct)
    {
        var ids = userIds.Distinct().ToList();
        return await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.FirstName + " " + u.LastName, ct);
    }

    private async Task<List<AdminActivityDto>> ActivityRowsAsync(List<LedgerTransaction> items, CancellationToken ct)
    {
        var mapped = await insights.MapTransactionsAsync(items, ct);
        var names = await NamesAsync(items.Select(t => t.UserId!.Value), ct);
        return items.Zip(mapped).Select(x => new AdminActivityDto(x.First.Id, x.Second.Reference, x.First.UserId!.Value,
            names.GetValueOrDefault(x.First.UserId!.Value, "?"), x.Second.TypeLabel, x.Second.Description,
            x.Second.Amount, x.Second.Status, x.First.CreatedAt)).ToList();
    }
}
