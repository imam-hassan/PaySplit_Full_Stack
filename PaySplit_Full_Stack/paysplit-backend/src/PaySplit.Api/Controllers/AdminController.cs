using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PaySplit.Api.Common;
using PaySplit.Api.Contracts;
using PaySplit.Api.Data;
using Microsoft.Extensions.Options;
using PaySplit.Api.Domain;
using PaySplit.Api.Integrations.Email;
using PaySplit.Api.Options;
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
    DocumentService documents,
    PayInService payIns,
    PaySplit.Api.Integrations.Monnify.IMonnifyClient monnify,
    IConfiguration config,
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

        // Staff accounts aren't employees: leave admins out of every user count.
        var adminIds = AdminIds();
        var users = db.Users.AsNoTracking().Where(u => !adminIds.Contains(u.Id));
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
            await ActivityRowsAsync(recent, ct),
            await db.PayIns.Select(p => p.UserId).Distinct().CountAsync(ct),
            await RecentPayInsAsync(ct));
    }

    /// <summary>Ids of everyone with the Admin role, as a query (runs inside the database).</summary>
    private IQueryable<Guid> AdminIds() =>
        from ur in db.UserRoles
        join r in db.Roles on ur.RoleId equals r.Id
        where r.Name == Roles.Admin
        select ur.UserId;

    private async Task<List<AdminPayInDto>> RecentPayInsAsync(CancellationToken ct)
    {
        var rows = await db.LedgerTransactions.AsNoTracking()
            .Where(t => t.Type == LedgerTransactionType.PayIn && t.UserId != null)
            .OrderByDescending(t => t.CreatedAt).Take(7)
            .Join(db.Users, t => t.UserId, u => u.Id, (t, u) => new { t.Id, t.UserId, u.FirstName, u.LastName, u.Email, t.DisplayReference, t.Reference, t.Amount, t.CreatedAt })
            .ToListAsync(ct);
        return rows.Select(r => new AdminPayInDto(r.Id, r.UserId!.Value, $"{r.FirstName} {r.LastName}".Trim(), r.Email ?? "",
            string.IsNullOrEmpty(r.DisplayReference) ? r.Reference : r.DisplayReference, "Completed", r.Amount, r.CreatedAt)).ToList();
    }

    /// <summary>Receipt PDF for any user's transaction (the download button on the overview).</summary>
    [HttpGet("transactions/{id:guid}/receipt")]
    public async Task<IActionResult> Receipt(Guid id, CancellationToken ct)
    {
        var userId = await db.LedgerTransactions.AsNoTracking().Where(t => t.Id == id).Select(t => t.UserId).SingleOrDefaultAsync(ct)
                     ?? throw AppException.NotFound("Transaction");
        var pdf = await documents.ReceiptPdfAsync(userId, id, ct);
        return File(pdf, "application/pdf", $"paysplit-receipt-{id:N}.pdf");
    }

    // ---------- Users ----------

    /// <summary>Search by name, email, phone or account number. Filter by kyc=Verified|NotStarted|Failed and frozen=true|false.</summary>
    [HttpGet("users")]
    public async Task<ActionResult<PagedResult<AdminUserRowDto>>> Users([FromQuery] string? search, [FromQuery] KycStatus? kyc,
        [FromQuery] bool? frozen, [FromQuery] int? page, [FromQuery] int? pageSize, CancellationToken ct, [FromQuery] bool? verified = null)
    {
        var (p, size) = Paging.Normalize(page, pageSize);
        var adminIds = AdminIds();
        var q = db.Users.AsNoTracking().Where(u => !adminIds.Contains(u.Id));
        if (kyc is { } k) q = q.Where(u => u.KycStatus == k);
        if (verified is { } v) q = q.Where(u => (u.KycStatus == KycStatus.Verified) == v);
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

    /// <summary>
    /// "Pay salary" on the All Employee table. Needs an Idempotency-Key header, so pressing twice never pays twice.
    /// In demo mode (Dev:AllowSimulatedPayIns on the Monnify sandbox) the salary is recorded straight into the employee's account through
    /// the normal pay-in path. Otherwise PaySplit sends a real Monnify transfer from the company wallet to the
    /// employee's PaySplit account; when it lands, the usual webhook records it and runs their split.
    /// </summary>
    [HttpPost("users/{id:guid}/pay-salary")]
    [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("money")]
    public async Task<ActionResult<PaySalaryResult>> PaySalary(Guid id, PaySalaryRequest req,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length > 100)
            throw AppException.BadRequest("idempotency_key_required", "Missing Idempotency-Key header.");
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == id, ct) ?? throw AppException.NotFound("User");
        if (user.IsFrozen) throw AppException.BadRequest("account_frozen", "This account is frozen. Unfreeze it before paying salary.");
        var account = await db.CollectionAccounts.AsNoTracking().SingleOrDefaultAsync(a => a.UserId == id, ct)
                      ?? throw AppException.BadRequest("no_account", "This employee has no PaySplit account yet. They need to finish KYC first.");

        // Same key, same reference: a retried click finds the first payment instead of making a second one.
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"{id}:{idempotencyKey}")));
        var reference = "SAL-" + hash[..20];
        var existing = await db.PayIns.AsNoTracking().SingleOrDefaultAsync(p => p.ProviderReference == reference, ct);
        if (existing is not null) return new PaySalaryResult("Recorded", reference, existing.Amount);

        var employer = await db.SplitSettings.AsNoTracking().Where(s => s.UserId == id).Select(s => s.EmployerName).SingleOrDefaultAsync(ct);
        var sender = string.IsNullOrWhiteSpace(employer) ? "PaySplit Payroll" : employer;
        PaySalaryResult result;
        if (DemoMode.SimulatedPayInsAllowed(config))
        {
            var payIn = await payIns.RecordSalaryAsync(id, req.AmountKobo, sender, reference, ct);
            result = new PaySalaryResult("Recorded", reference, payIn.Amount);
        }
        else
        {
            await monnify.InitiateTransferAsync(new PaySplit.Api.Integrations.Monnify.MonnifyTransferRequest(
                req.AmountKobo / 100m, reference, $"Salary {AppTime.ToLagos(clock.UtcNow()):MMM yyyy}",
                account.BankCode, account.AccountNumber, account.AccountName), ct);
            result = new PaySalaryResult("Sent", reference, req.AmountKobo);
        }
        Audit("PaySalary", "User", id, $"NGN {MoneyFormat.ToNaira(req.AmountKobo):N2} · {reference} · {result.Status}");
        await db.SaveChangesAsync(ct);
        return result;
    }

    /// <summary>An employee's profile photo, for the admin details page.</summary>
    [HttpGet("users/{id:guid}/avatar")]
    public async Task<IActionResult> UserAvatar(Guid id, CancellationToken ct)
    {
        var avatar = await db.UserAvatars.AsNoTracking().SingleOrDefaultAsync(a => a.UserId == id, ct);
        if (avatar is null) return NotFound();
        Response.Headers.CacheControl = "private, max-age=86400";
        return File(avatar.Data, avatar.ContentType);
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
                rules.Count(r => r.BeneficiaryId == b.Id && r.IsActive), benTotals.GetValueOrDefault(b.Id), b.CreatedAt, b.Category, b.Narration)).ToList(),
            rules.Select(r => r.ToDto(used.GetValueOrDefault(r.Id))).ToList(),
            runs.Select(r => r.ToSummary()).ToList(),
            await insights.MapTransactionsAsync(txns, ct),
            await db.PayIns.Where(x => x.UserId == id).SumAsync(x => (long?)x.Amount, ct) ?? 0,
            benTotals.Values.Sum(), user.AvatarUpdatedAt?.Ticks);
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

    /// <summary>
    /// Sends one email straight away (not through the queue) to the signed-in admin, so SMTP settings
    /// can be checked in one click. Returns the server's error message if it fails.
    /// </summary>
    [HttpPost("system/test-email")]
    public async Task<ActionResult<TestEmailResult>> TestEmail([FromServices] IEmailTransport transport,
        [FromServices] IOptions<EmailOptions> email, [FromServices] ILogger<AdminController> logger, CancellationToken ct)
    {
        var me = await db.Users.SingleAsync(u => u.Id == User.GetUserId(), ct);
        var mode = email.Value.Mode;
        try
        {
            await transport.SendAsync(me.Email!, $"{me.FirstName} {me.LastName}", "PaySplit test email",
                EmailTemplates.Wrap("Your email settings work",
                    $"<p>This test was sent at {DateTime.UtcNow:yyyy-MM-dd HH:mm} UTC.</p><p>If you can read this, PaySplit can send emails.</p>"), ct);
            Audit("system.test_email", "User", me.Id, $"mode={mode}");
            await db.SaveChangesAsync(ct);
            return new TestEmailResult(true, mode, Masking.Email(me.Email!),
                string.Equals(mode, "Smtp", StringComparison.OrdinalIgnoreCase)
                    ? null : "Email:Mode is Log, so the email was written to the API console instead of being sent.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Test email failed");
            return new TestEmailResult(false, mode, Masking.Email(me.Email!), ex.Message);
        }
    }

    /// <summary>One employee's activity, paged, with the same filters as the user's own list (e.g. category=wallets).</summary>
    [HttpGet("users/{id:guid}/transactions")]
    public async Task<ActionResult<PagedResult<TransactionDto>>> UserTransactions(Guid id, [FromQuery] int? page, [FromQuery] int? pageSize,
        [FromQuery] TransactionFilter filter, CancellationToken ct)
    {
        if (!await db.Users.AnyAsync(u => u.Id == id, ct)) throw AppException.NotFound("User");
        var (p, size) = Paging.Normalize(page, pageSize);
        var q = TransactionsController.Filter(db, id, filter);
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(t => t.CreatedAt).Skip((p - 1) * size).Take(size).ToListAsync(ct);
        return new PagedResult<TransactionDto>(await insights.MapTransactionsAsync(items, ct), p, size, total);
    }

    /// <summary>
    /// Remove a beneficiary for an employee (e.g. a wrong or reported account). Same as the user's own delete:
    /// soft delete, and any rules paying this person are switched off. The user is told and it is audited.
    /// </summary>
    [HttpDelete("users/{id:guid}/beneficiaries/{beneficiaryId:guid}")]
    public async Task<IActionResult> RemoveBeneficiary(Guid id, Guid beneficiaryId, CancellationToken ct)
    {
        var b = await db.Beneficiaries.SingleOrDefaultAsync(x => x.Id == beneficiaryId && x.UserId == id && !x.IsDeleted, ct)
                ?? throw AppException.NotFound("Beneficiary");
        b.IsDeleted = true;
        var rules = await db.SplitRules.Where(r => r.BeneficiaryId == beneficiaryId && r.IsActive).ToListAsync(ct);
        foreach (var r in rules) { r.IsActive = false; r.UpdatedAt = clock.UtcNow(); }
        await notifications.NotifyAsync(id, NotificationType.Security, "A beneficiary was removed",
            $"Our team removed {b.Nickname} from your beneficiaries." +
            (rules.Count > 0 ? $" {rules.Count} split rule(s) that paid them are now paused." : "") +
            " Contact support if you have questions.", ct: ct);
        Audit("beneficiary.remove", "Beneficiary", beneficiaryId, $"user={id}; rulesPaused={rules.Count}");
        await db.SaveChangesAsync(ct);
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
        var banks = await db.CollectionAccounts.AsNoTracking().Where(a => ids.Contains(a.UserId)).ToDictionaryAsync(a => a.UserId, a => a.BankName, ct);
        var kycs = (await db.KycVerifications.AsNoTracking().Where(k => ids.Contains(k.UserId) && k.Status == KycStatus.Verified)
                .Select(k => new { k.UserId, k.IdType, k.LivenessPassed, k.CreatedAt }).ToListAsync(ct))
            .GroupBy(k => k.UserId).ToDictionary(g => g.Key, g => g.OrderByDescending(k => k.CreatedAt).First());
        var paid = (await db.PayIns.AsNoTracking().Where(p => ids.Contains(p.UserId)).Select(p => new { p.UserId, p.Amount, p.PaidAt }).ToListAsync(ct))
            .GroupBy(p => p.UserId).ToDictionary(g => g.Key, g => g.ToList());
        var settings = await db.SplitSettings.AsNoTracking().Where(s => ids.Contains(s.UserId)).ToDictionaryAsync(s => s.UserId, ct);
        var thisMonth = PayCycle.KeyFor(clock.UtcNow());

        return users.Select(u =>
        {
            var kyc = kycs.GetValueOrDefault(u.Id);
            var pays = paid.GetValueOrDefault(u.Id) ?? [];
            var s = settings.GetValueOrDefault(u.Id);
            return new AdminUserRowDto(u.Id, u.FullName, u.Email ?? "", u.PhoneNumber, u.KycStatus, u.IsFrozen,
                accounts.GetValueOrDefault(u.Id),
                balances.Where(b => b.UserId == u.Id && b.Type == LedgerAccountType.Collection).Sum(b => b.Balance),
                balances.Where(b => b.UserId == u.Id && b.Type == LedgerAccountType.Savings).Sum(b => b.Balance),
                ruleCounts.GetValueOrDefault(u.Id), u.CreatedAt, u.LastLoginAt,
                banks.GetValueOrDefault(u.Id), kyc?.IdType, kyc?.LivenessPassed ?? false,
                pays.Sum(p => p.Amount), s?.PayDay, s?.ExpectedIncome,
                pays.Any(p => PayCycle.KeyFor(p.PaidAt) == thisMonth));
        }).ToList();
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
