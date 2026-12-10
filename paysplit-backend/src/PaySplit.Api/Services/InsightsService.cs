using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PaySplit.Api.Common;
using PaySplit.Api.Contracts;
using PaySplit.Api.Data;
using PaySplit.Api.Domain;

namespace PaySplit.Api.Services;

/// <summary>Read-only views for the dashboard, analytics, history and admin overview. Never changes data.</summary>
public class InsightsService(AppDbContext db, SplitService splits, LedgerService ledger, TimeProvider clock)
{
    // Analytics counts every money-moving type except savings withdrawals and internal transfer settlement.

    // ---------- Transactions ----------

    /// <summary>User-facing rows. TransferSettled is internal bookkeeping, so callers exclude it.</summary>
    public async Task<List<TransactionDto>> MapTransactionsAsync(List<LedgerTransaction> items, CancellationToken ct)
    {
        var transferIds = items.Where(t => t.TransferId != null).Select(t => t.TransferId!.Value).Distinct().ToList();
        var walletIds = items.Where(t => t.SavingsWalletId != null).Select(t => t.SavingsWalletId!.Value).Distinct().ToList();
        var payInIds = items.Where(t => t.PayInId != null).Select(t => t.PayInId!.Value).Distinct().ToList();

        var transfers = await db.Transfers.AsNoTracking().Where(t => transferIds.Contains(t.Id))
            .Select(t => new { t.Id, t.Status, t.DestinationAccountName, t.BeneficiaryId })
            .ToDictionaryAsync(t => t.Id, ct);
        var beneficiaryIds = transfers.Values.Where(t => t.BeneficiaryId != null).Select(t => t.BeneficiaryId!.Value).Distinct().ToList();
        var nicknames = await db.Beneficiaries.AsNoTracking().Where(b => beneficiaryIds.Contains(b.Id))
            .ToDictionaryAsync(b => b.Id, b => b.Nickname, ct);
        var wallets = await db.SavingsWallets.AsNoTracking().Where(w => walletIds.Contains(w.Id))
            .Select(w => new { w.Id, w.Name, w.Category })
            .ToDictionaryAsync(w => w.Id, ct);
        var senders = await db.PayIns.AsNoTracking().Where(p => payInIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => p.SenderName, ct);

        return items.Select(t =>
        {
            var wallet = t.SavingsWalletId is { } wid && wallets.TryGetValue(wid, out var w) ? w : null;
            var transfer = t.TransferId is { } tid && transfers.TryGetValue(tid, out var tr) ? tr : null;
            string? beneficiaryName = transfer?.BeneficiaryId is { } bid && nicknames.TryGetValue(bid, out var nick) ? nick : transfer?.DestinationAccountName;

            var (sign, direction, category, destName, destType) = t.Type switch
            {
                LedgerTransactionType.PayIn => (1, "in", "Salary",
                    t.PayInId is { } pid && senders.TryGetValue(pid, out var s) ? s : null, (string?)null),
                LedgerTransactionType.SavingsAllocation => (-1, "savings", wallet?.Category ?? "Savings", wallet?.Name, "Wallet"),
                LedgerTransactionType.SavingsWithdrawal => (1, "in", wallet?.Category ?? "Savings", wallet?.Name, "Wallet"),
                LedgerTransactionType.TransferHold => (-1, "out", "Beneficiary", beneficiaryName, "Beneficiary"),
                LedgerTransactionType.TransferRefund => (1, "in", "Refund", beneficiaryName, "Beneficiary"),
                LedgerTransactionType.TransferReversal => (1, "in", "Refund", beneficiaryName, "Beneficiary"),
                _ => (0, "internal", "Internal", (string?)null, (string?)null),
            };
            var status = t.Type == LedgerTransactionType.TransferHold && transfer is not null
                ? Mappers.TransferStatusLabel(transfer.Status)
                : "Success";

            return new TransactionDto(t.Id, t.DisplayReference, t.Type, DocumentService.Humanize(t.Type), category, t.Description,
                sign * t.Amount, direction, status, destName, destType, t.CreatedAt, t.SplitRunId, t.TransferId, t.SavingsWalletId);
        }).ToList();
    }

    // ---------- Analytics ----------

    /// <param name="userId">null = whole platform (admin).</param>
    public async Task<AnalyticsDto> AnalyticsAsync(Guid? userId, DateOnly from, DateOnly to, string groupBy, CancellationToken ct)
    {
        groupBy = groupBy.ToLowerInvariant() is "day" or "week" ? groupBy.ToLowerInvariant() : "month";
        var fromUtc = AppTime.LagosToUtc(from.ToDateTime(TimeOnly.MinValue));
        var toUtc = AppTime.LagosToUtc(to.AddDays(1).ToDateTime(TimeOnly.MinValue));
        var length = toUtc - fromUtc;
        var prevFromUtc = fromUtc - length;

        var q = db.LedgerTransactions.AsNoTracking()
            .Where(t => t.Type != LedgerTransactionType.SavingsWithdrawal && t.Type != LedgerTransactionType.TransferSettled
                        && t.CreatedAt >= prevFromUtc && t.CreatedAt < toUtc);
        if (userId is { } uid) q = q.Where(t => t.UserId == uid);

        var rows = await q.Select(t => new { t.CreatedAt, t.Type, t.Amount, t.SavingsWalletId, t.TransferId }).ToListAsync(ct);
        var current = rows.Where(r => r.CreatedAt >= fromUtc).ToList();
        var previous = rows.Where(r => r.CreatedAt < fromUtc).ToList();

        // Series with empty periods filled in.
        var buckets = new List<(string Label, DateOnly Start, DateOnly End)>();
        var cursor = PeriodStart(from, groupBy);
        while (cursor <= to)
        {
            var next = groupBy switch { "day" => cursor.AddDays(1), "week" => cursor.AddDays(7), _ => cursor.AddMonths(1) };
            buckets.Add((Label(cursor, groupBy), cursor, next));
            cursor = next;
        }

        var series = buckets.Select(b =>
        {
            var inBucket = current.Where(r =>
            {
                var d = DateOnly.FromDateTime(AppTime.ToLagos(r.CreatedAt));
                return d >= b.Start && d < b.End;
            }).ToList();
            var inflow = inBucket.Where(r => r.Type == LedgerTransactionType.PayIn).Sum(r => r.Amount);
            var wallets = inBucket.Where(r => r.Type == LedgerTransactionType.SavingsAllocation).Sum(r => r.Amount);
            var bens = inBucket.Where(r => r.Type == LedgerTransactionType.TransferHold).Sum(r => r.Amount);
            var refunds = inBucket.Where(r => r.Type is LedgerTransactionType.TransferRefund or LedgerTransactionType.TransferReversal).Sum(r => r.Amount);
            return new CashFlowPointDto(b.Label, b.Start, inflow, wallets, bens, refunds, wallets + bens - refunds);
        }).ToList();

        var totalIn = current.Where(r => r.Type == LedgerTransactionType.PayIn).Sum(r => r.Amount);
        var totalWallets = current.Where(r => r.Type == LedgerTransactionType.SavingsAllocation).Sum(r => r.Amount);
        var totalBens = current.Where(r => r.Type == LedgerTransactionType.TransferHold).Sum(r => r.Amount);
        var totalRefunds = current.Where(r => r.Type is LedgerTransactionType.TransferRefund or LedgerTransactionType.TransferReversal).Sum(r => r.Amount);
        var prevIn = previous.Where(r => r.Type == LedgerTransactionType.PayIn).Sum(r => r.Amount);
        var prevOut = previous.Where(r => r.Type is LedgerTransactionType.SavingsAllocation or LedgerTransactionType.TransferHold).Sum(r => r.Amount);
        var curOut = totalWallets + totalBens;

        // Breakdown by destination.
        var byDestination = new List<BreakdownDto>();
        var byCategory = new List<BreakdownDto>();
        var outTotal = Math.Max(1, curOut);
        if (userId is not null)
        {
            var walletSums = current.Where(r => r.Type == LedgerTransactionType.SavingsAllocation && r.SavingsWalletId != null)
                .GroupBy(r => r.SavingsWalletId!.Value).ToDictionary(g => g.Key, g => g.Sum(r => r.Amount));
            var walletIdList = walletSums.Keys.ToList();
            var walletInfo = await db.SavingsWallets.AsNoTracking().Where(w => walletIdList.Contains(w.Id))
                .Select(w => new { w.Id, w.Name, w.Category, w.AccentColor }).ToListAsync(ct);
            byDestination.AddRange(walletInfo.Select(w =>
                new BreakdownDto(w.Name, "Wallet", w.Id, w.Category, w.AccentColor, walletSums[w.Id], Mappers.Percent(walletSums[w.Id], outTotal))));

            var transferIds = current.Where(r => r.Type == LedgerTransactionType.TransferHold && r.TransferId != null)
                .Select(r => r.TransferId!.Value).ToList();
            var bens = await db.Transfers.AsNoTracking().Where(t => transferIds.Contains(t.Id))
                .GroupBy(t => new { t.BeneficiaryId, t.DestinationAccountName })
                .Select(g => new { g.Key.BeneficiaryId, g.Key.DestinationAccountName, Total = g.Sum(t => t.Amount) })
                .ToListAsync(ct);
            var benIds = bens.Where(b => b.BeneficiaryId != null).Select(b => b.BeneficiaryId!.Value).ToList();
            var nicknames = await db.Beneficiaries.AsNoTracking().Where(b => benIds.Contains(b.Id)).ToDictionaryAsync(b => b.Id, b => b.Nickname, ct);
            byDestination.AddRange(bens.Select(b => new BreakdownDto(
                b.BeneficiaryId is { } id && nicknames.TryGetValue(id, out var n) ? n : b.DestinationAccountName,
                "Beneficiary", b.BeneficiaryId, "Beneficiary", null, b.Total, Mappers.Percent(b.Total, outTotal))));

            byCategory.AddRange(walletInfo.GroupBy(w => w.Category).Select(g =>
            {
                var amount = g.Sum(w => walletSums[w.Id]);
                return new BreakdownDto(g.Key, "Category", null, g.Key, null, amount, Mappers.Percent(amount, outTotal));
            }));
            if (totalBens > 0) byCategory.Add(new BreakdownDto("Beneficiaries", "Category", null, "Beneficiary", null, totalBens, Mappers.Percent(totalBens, outTotal)));
        }

        return new AnalyticsDto(from, to, groupBy, totalIn, totalWallets, totalBens, totalRefunds,
            Change(totalIn, prevIn), Change(curOut, prevOut), series,
            byDestination.OrderByDescending(b => b.Amount).ToList(),
            byCategory.OrderByDescending(b => b.Amount).ToList());
    }

    // ---------- Dashboard pieces ----------

    public async Task<PartitionDto> PartitionAsync(Guid userId, CancellationToken ct)
    {
        var key = PayCycle.KeyFor(clock.UtcNow());
        var monthStart = DateOnly.ParseExact(key + "-01", "yyyy-MM-dd");
        var startUtc = AppTime.LagosToUtc(monthStart.ToDateTime(TimeOnly.MinValue));
        var endUtc = AppTime.LagosToUtc(monthStart.AddMonths(1).ToDateTime(TimeOnly.MinValue));

        var sums = await db.LedgerTransactions.AsNoTracking()
            .Where(t => t.UserId == userId && t.CreatedAt >= startUtc && t.CreatedAt < endUtc
                        && t.Type != LedgerTransactionType.SavingsWithdrawal && t.Type != LedgerTransactionType.TransferSettled)
            .GroupBy(t => t.Type)
            .Select(g => new { Type = g.Key, Total = g.Sum(t => t.Amount) })
            .ToDictionaryAsync(x => x.Type, x => x.Total, ct);

        var income = sums.GetValueOrDefault(LedgerTransactionType.PayIn);
        var wallets = sums.GetValueOrDefault(LedgerTransactionType.SavingsAllocation);
        var bens = sums.GetValueOrDefault(LedgerTransactionType.TransferHold)
                   - sums.GetValueOrDefault(LedgerTransactionType.TransferRefund)
                   - sums.GetValueOrDefault(LedgerTransactionType.TransferReversal);
        bens = Math.Max(0, bens);
        var remaining = Math.Max(0, income - wallets - bens);
        return new PartitionDto(key, income, wallets, bens, remaining, Mappers.Percent(remaining, income));
    }

    public async Task<UpcomingSplitDto> UpcomingAsync(Guid userId, CancellationToken ct)
    {
        var now = clock.UtcNow();
        var settings = await splits.GetSettingsAsync(userId, ct);
        var plan = await splits.PreviewAsync(userId, null, null, ct);
        var nextPayDate = PayCycle.NextPayDate(settings.PayDay, now);

        var pending = await splits.PendingPayInsQuery(userId).AsNoTracking().OrderBy(p => p.PaidAt).ToListAsync(ct);
        var scheduledFor = settings.AutoRun && settings.TriggerMode == SplitTriggerMode.OnPayDay ? nextPayDate : (DateOnly?)null;
        var pendingDtos = pending.Select(p => new PendingInflowDto(p.Id, p.Amount, p.SenderName, p.CreatedAt,
            p.CycleKey != PayCycle.KeyFor(now) ? DateOnly.FromDateTime(AppTime.ToLagos(now)) : scheduledFor)).ToList();

        var balance = (await ledger.GetUserAccountAsync(userId, LedgerAccountType.Collection, ct)).Balance;
        var fundStatus = pending.Count > 0 || (plan.AllocatedAmount > 0 && balance >= plan.AllocatedAmount) ? "Available" : "Unavailable";

        return new UpcomingSplitDto(settings.TriggerMode, settings.AutoRun, nextPayDate, fundStatus, pendingDtos, plan.ToDto());
    }

    public async Task<SetupChecklistDto> ChecklistAsync(AppUser user, bool hasAccount, CancellationToken ct)
    {
        var hasDestination = await db.Beneficiaries.AnyAsync(b => b.UserId == user.Id && !b.IsDeleted, ct)
                             || await db.SavingsWallets.AnyAsync(w => w.UserId == user.Id && !w.IsArchived, ct);
        var hasRule = await db.SplitRules.AnyAsync(r => r.UserId == user.Id && r.IsActive, ct);
        var hasPayIn = await db.PayIns.AnyAsync(p => p.UserId == user.Id, ct);

        var steps = new List<SetupStepDto>
        {
            new("signup", "Signup account", "Create your PaySplit account", true),
            new("kyc", "Complete KYC", "Verify using a government-issued ID", user.KycStatus == KycStatus.Verified),
            new("salary_source", "Add salary source", "Get your dedicated account number and give it to your employer", hasAccount),
            new("destination", "Add a destination", "Create a wallet or add a beneficiary", hasDestination),
            new("rule", "Set your first rule", "Decide where each part of your salary goes", hasRule),
            new("first_inflow", "Receive your first salary", "Your rules run automatically when money lands", hasPayIn),
        };
        return new SetupChecklistDto((int)Math.Round(steps.Count(s => s.Done) * 100.0 / steps.Count), steps);
    }

    // ---------- helpers ----------

    private static DateOnly PeriodStart(DateOnly d, string groupBy) => groupBy switch
    {
        "day" => d,
        "week" => d.AddDays(-(((int)d.DayOfWeek + 6) % 7)), // Monday
        _ => new DateOnly(d.Year, d.Month, 1),
    };

    private static string Label(DateOnly d, string groupBy) => groupBy == "month"
        ? d.ToString("MMM yy", CultureInfo.InvariantCulture)
        : d.ToString("MMM dd", CultureInfo.InvariantCulture);

    private static double? Change(long current, long previous) =>
        previous == 0 ? null : Math.Round((current - previous) * 100.0 / previous, 1);
}
