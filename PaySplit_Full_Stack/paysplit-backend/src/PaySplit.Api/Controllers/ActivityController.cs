using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PaySplit.Api.Common;
using PaySplit.Api.Contracts;
using PaySplit.Api.Data;
using PaySplit.Api.Domain;
using PaySplit.Api.Services;

namespace PaySplit.Api.Controllers;

public record TransactionFilter(
    string? Direction,   // in | out | savings
    string? Category,    // all | wallets | beneficiaries | salary | refunds
    string? Search,      // reference or description
    DateTime? From,
    DateTime? To,
    Guid? SplitRunId,
    Guid? TransferId,
    Guid? SavingsWalletId,
    Guid? BeneficiaryId);

[ApiController]
[Authorize]
[Route("api/transactions")]
public class TransactionsController(AppDbContext db, DocumentService documents, InsightsService insights, TimeProvider clock) : ControllerBase
{
    /// <summary>Everything that moved money in or out of the collection account or wallets, newest first.</summary>
    [HttpGet]
    public async Task<ActionResult<PagedResult<TransactionDto>>> List([FromQuery] int? page, [FromQuery] int? pageSize,
        [FromQuery] TransactionFilter filter, CancellationToken ct)
    {
        var (p, size) = Paging.Normalize(page, pageSize);
        var q = Filtered(User.GetUserId(), filter);
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(t => t.CreatedAt).Skip((p - 1) * size).Take(size).ToListAsync(ct);
        return new PagedResult<TransactionDto>(await insights.MapTransactionsAsync(items, ct), p, size, total);
    }

    /// <summary>The same filters as the list, as a CSV download (up to 5,000 rows).</summary>
    [HttpGet("export")]
    public async Task<IActionResult> Export([FromQuery] TransactionFilter filter, CancellationToken ct)
    {
        var items = await Filtered(User.GetUserId(), filter).OrderByDescending(t => t.CreatedAt).Take(5_000).ToListAsync(ct);
        var rows = await insights.MapTransactionsAsync(items, ct);

        var sb = new StringBuilder();
        sb.AppendLine("Date (WAT),Reference,Type,Category,Destination,Description,Status,Amount (NGN)");
        foreach (var r in rows)
            sb.AppendLine(string.Join(',',
                AppTime.ToLagos(r.CreatedAt).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                DocumentService.Csv(r.Reference), DocumentService.Csv(r.TypeLabel), DocumentService.Csv(r.Category),
                DocumentService.Csv(r.DestinationName ?? ""), DocumentService.Csv(r.Description), DocumentService.Csv(r.Status),
                (r.Amount / 100m).ToString("0.00", CultureInfo.InvariantCulture)));

        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
        return File(bytes, "text/csv", $"paysplit-transactions-{AppTime.ToLagos(clock.UtcNow()):yyyyMMdd-HHmm}.csv");
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<TransactionDetailDto>> Detail(Guid id, CancellationToken ct)
    {
        var userId = User.GetUserId();
        var t = await db.LedgerTransactions.AsNoTracking()
                    .Include(x => x.Entries).ThenInclude(e => e.Account)
                    .SingleOrDefaultAsync(x => x.Id == id && x.UserId == userId, ct)
                ?? throw AppException.NotFound("Transaction");

        var transfer = t.TransferId is { } tid ? await db.Transfers.AsNoTracking().SingleOrDefaultAsync(x => x.Id == tid, ct) : null;
        var payIn = t.PayInId is { } pid ? await db.PayIns.AsNoTracking().SingleOrDefaultAsync(x => x.Id == pid, ct) : null;
        var split = payIn is not null && await db.SplitRuns.AnyAsync(r => r.PayInId == payIn.Id, ct);

        // Show the user's own accounts; system accounts appear as plain bank transfers.
        var entries = t.Entries.Select(e => e.Account!.UserId == userId
            ? new EntryDto(e.Account.Name, e.Account.Type, e.Amount, e.BalanceAfter)
            : new EntryDto(e.Account.Type == LedgerAccountType.ExternalInflow ? "Incoming bank transfer" : "Outgoing bank transfer", e.Account.Type, e.Amount, null))
            .ToList();

        var dto = (await insights.MapTransactionsAsync([t], ct))[0];
        return new TransactionDetailDto(dto, entries, transfer?.ToDto(),
            payIn is null ? null : new PayInDto(payIn.Id, payIn.Amount, payIn.ProviderFee, payIn.SenderName, payIn.ProviderReference, payIn.PaidAt, split));
    }

    [HttpGet("{id:guid}/receipt")]
    public async Task<IActionResult> Receipt(Guid id, CancellationToken ct)
    {
        var pdf = await documents.ReceiptPdfAsync(User.GetUserId(), id, ct);
        return File(pdf, "application/pdf", $"paysplit-receipt-{id:N}.pdf");
    }

    private IQueryable<LedgerTransaction> Filtered(Guid userId, TransactionFilter f) => Filter(db, userId, f);

    /// <summary>Shared with the admin employee page, so both lists filter the same way.</summary>
    internal static IQueryable<LedgerTransaction> Filter(AppDbContext db, Guid userId, TransactionFilter f)
    {
        // TransferSettled is internal bookkeeping (in-transit -> paid out); the transfer's status shows on its TransferHold row.
        var q = db.LedgerTransactions.AsNoTracking().Where(t => t.UserId == userId && t.Type != LedgerTransactionType.TransferSettled);

        q = f.Direction?.ToLowerInvariant() switch
        {
            "in" => q.Where(t => t.Type == LedgerTransactionType.PayIn || t.Type == LedgerTransactionType.SavingsWithdrawal
                                 || t.Type == LedgerTransactionType.TransferRefund || t.Type == LedgerTransactionType.TransferReversal),
            "out" => q.Where(t => t.Type == LedgerTransactionType.TransferHold || t.Type == LedgerTransactionType.SavingsAllocation),
            "savings" => q.Where(t => t.Type == LedgerTransactionType.SavingsAllocation || t.Type == LedgerTransactionType.SavingsWithdrawal),
            _ => q,
        };
        q = f.Category?.ToLowerInvariant() switch
        {
            "wallets" => q.Where(t => t.SavingsWalletId != null),
            "beneficiaries" => q.Where(t => t.TransferId != null),
            "salary" => q.Where(t => t.Type == LedgerTransactionType.PayIn),
            "refunds" => q.Where(t => t.Type == LedgerTransactionType.TransferRefund || t.Type == LedgerTransactionType.TransferReversal),
            _ => q,
        };
        if (f.From is { } fromDate) q = q.Where(t => t.CreatedAt >= fromDate.ToUniversalTime());
        if (f.To is { } toDate) q = q.Where(t => t.CreatedAt < toDate.ToUniversalTime());
        if (f.SplitRunId is { } r) q = q.Where(t => t.SplitRunId == r);
        if (f.TransferId is { } tr) q = q.Where(t => t.TransferId == tr);
        if (f.SavingsWalletId is { } w) q = q.Where(t => t.SavingsWalletId == w);
        if (f.BeneficiaryId is { } b) q = q.Where(t => t.TransferId != null && db.Transfers.Any(x => x.Id == t.TransferId && x.BeneficiaryId == b));
        if (!string.IsNullOrWhiteSpace(f.Search))
        {
            // Lower-case both sides: Postgres compares text case-sensitively (SQLite didn't).
            var term = f.Search.Trim().ToLower();
            q = q.Where(t => t.DisplayReference.ToLower().Contains(term) || t.Description.ToLower().Contains(term));
        }
        return q;
    }
}

[ApiController]
[Authorize]
[Route("api/statements")]
public class StatementsController(DocumentService documents) : ControllerBase
{
    /// <summary>Statement of the collection account. format=pdf (default), csv or json. Dates are Nigerian dates.</summary>
    [HttpGet]
    public async Task<IActionResult> Get([FromQuery] DateOnly from, [FromQuery] DateOnly to, [FromQuery] string? format, CancellationToken ct)
    {
        var data = await documents.StatementAsync(User.GetUserId(), from, to, ct);
        var name = $"paysplit-statement-{from:yyyyMMdd}-{to:yyyyMMdd}";
        return (format ?? "pdf").ToLowerInvariant() switch
        {
            "csv" => File(documents.StatementCsv(data), "text/csv", name + ".csv"),
            "json" => Ok(data),
            _ => File(documents.StatementPdf(data), "application/pdf", name + ".pdf"),
        };
    }
}

[ApiController]
[Authorize]
[Route("api/notifications")]
public class NotificationsController(AppDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<PagedResult<NotificationDto>>> List([FromQuery] int? page, [FromQuery] int? pageSize,
        [FromQuery] bool unreadOnly, CancellationToken ct)
    {
        var userId = User.GetUserId();
        var (p, size) = Paging.Normalize(page, pageSize);
        var q = db.Notifications.AsNoTracking().Where(n => n.UserId == userId && (!unreadOnly || !n.IsRead));
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(n => n.CreatedAt).Skip((p - 1) * size).Take(size).ToListAsync(ct);
        return new PagedResult<NotificationDto>(items.Select(n => n.ToDto()).ToList(), p, size, total);
    }

    [HttpGet("unread-count")]
    public async Task<ActionResult<int>> UnreadCount(CancellationToken ct)
    {
        var userId = User.GetUserId();
        return await db.Notifications.CountAsync(n => n.UserId == userId && !n.IsRead, ct);
    }

    [HttpPost("{id:guid}/read")]
    public async Task<IActionResult> MarkRead(Guid id, CancellationToken ct)
    {
        var userId = User.GetUserId();
        var n = await db.Notifications.SingleOrDefaultAsync(x => x.Id == id && x.UserId == userId, ct) ?? throw AppException.NotFound("Notification");
        n.IsRead = true;
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpPost("read-all")]
    public async Task<IActionResult> MarkAllRead(CancellationToken ct)
    {
        var userId = User.GetUserId();
        await db.Notifications.Where(n => n.UserId == userId && !n.IsRead).ExecuteUpdateAsync(s => s.SetProperty(n => n.IsRead, true), ct);
        return NoContent();
    }
}

[ApiController]
[Authorize]
[Route("api/dashboard")]
public class DashboardController(
    AppDbContext db, LedgerService ledger, SplitService splits, InsightsService insights, TokenService tokens) : ControllerBase
{
    /// <summary>Everything the dashboard screen needs in one call.</summary>
    [HttpGet]
    public async Task<ActionResult<DashboardDto>> Get(CancellationToken ct)
    {
        var userId = User.GetUserId();
        var user = await db.Users.AsNoTracking().SingleAsync(u => u.Id == userId, ct);
        var account = await db.CollectionAccounts.AsNoTracking().SingleOrDefaultAsync(a => a.UserId == userId, ct);
        var collection = await ledger.GetUserAccountAsync(userId, LedgerAccountType.Collection, ct);
        var inTransit = await ledger.GetUserAccountAsync(userId, LedgerAccountType.InTransit, ct);

        // Split Allocation card: planned monthly split against the salary baseline.
        var settings = await splits.GetSettingsAsync(userId, ct);
        var baseline = await splits.BaselineAsync(userId, settings, ct);
        var plan = await splits.PreviewAsync(userId, baseline, null, ct);
        var activeRules = await db.SplitRules.CountAsync(r => r.UserId == userId && r.IsActive, ct);

        // Wallets card.
        var wallets = await db.SavingsWallets.AsNoTracking().Include(w => w.LedgerAccount)
            .Where(w => w.UserId == userId && !w.IsArchived).OrderBy(w => w.CreatedAt).ToListAsync(ct);

        var lastRun = await db.SplitRuns.AsNoTracking().Include(r => r.Allocations)
            .Where(r => r.UserId == userId).OrderByDescending(r => r.CreatedAt).FirstOrDefaultAsync(ct);

        var recent = await db.LedgerTransactions.AsNoTracking()
            .Where(t => t.UserId == userId && t.Type != LedgerTransactionType.TransferSettled)
            .OrderByDescending(t => t.CreatedAt).Take(5).ToListAsync(ct);

        var notes = await db.Notifications.AsNoTracking().Where(n => n.UserId == userId)
            .OrderByDescending(n => n.CreatedAt).Take(5).ToListAsync(ct);
        var unread = await db.Notifications.CountAsync(n => n.UserId == userId && !n.IsRead, ct);

        return new DashboardDto(
            user.ToDto(account is not null, await tokens.RolesAsync(userId, ct)),
            account?.ToDto(),
            collection.Balance,
            inTransit.Balance,
            new SplitAllocationCardDto(plan.AllocatedAmount, activeRules, baseline, Mappers.Percent(plan.AllocatedAmount, baseline)),
            new WalletsCardDto(wallets.Sum(w => w.LedgerAccount!.Balance), wallets.Count, wallets.Count(w => w.TargetAmount != null),
                wallets.Select(w => w.ToDto()).ToList()),
            await insights.UpcomingAsync(userId, ct),
            await insights.PartitionAsync(userId, ct),
            lastRun?.ToSummary(),
            await insights.MapTransactionsAsync(recent, ct),
            notes.Select(n => n.ToDto()).ToList(),
            unread,
            await insights.ChecklistAsync(user, account is not null, ct));
    }
}

[ApiController]
[Authorize]
[Route("api/analytics")]
public class AnalyticsController(InsightsService insights, TimeProvider clock) : ControllerBase
{
    /// <summary>
    /// Cash flow (inflow vs wallets vs beneficiaries) over time, and where the money went.
    /// Defaults to the last 6 months by month. groupBy = day | week | month. Dates are Nigerian dates.
    /// </summary>
    [HttpGet]
    public async Task<ActionResult<AnalyticsDto>> Get([FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] string? groupBy, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(AppTime.ToLagos(clock.UtcNow()));
        var end = to ?? today;
        var start = from ?? new DateOnly(end.Year, end.Month, 1).AddMonths(-5);
        if (end < start) throw AppException.BadRequest("invalid_range", "'to' must be on or after 'from'.");
        if (end.DayNumber - start.DayNumber > 731) throw AppException.BadRequest("invalid_range", "Pick a range of two years or less.");
        var group = groupBy ?? (end.DayNumber - start.DayNumber <= 31 ? "day" : "month");
        return await insights.AnalyticsAsync(User.GetUserId(), start, end, group, ct);
    }
}
