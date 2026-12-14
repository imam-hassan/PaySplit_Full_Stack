using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PaySplit.Api.Common;
using PaySplit.Api.Data;
using PaySplit.Api.Domain;

namespace PaySplit.Api.Services;

public enum RunOutcomeKind { Started, AlreadyRan, NotEligible }

public record RunOutcome(RunOutcomeKind Kind, SplitRun? Run, string? Message);

/// <summary>
/// Runs splits. Every run, in one database transaction:
///   1. Work out the plan (pure maths in SplitCalculator).
///   2. Insert the SplitRun. (UserId, RunKey) is unique, so the same pay-in can't be split twice.
///   3. Savings: move money Collection -> Savings straight away.
///   4. Beneficiaries: move money Collection -> InTransit and create a Transfer for the worker to send.
/// Nothing touches Monnify inside the transaction; the TransferWorker sends transfers afterwards.
/// </summary>
public class SplitService(
    AppDbContext db,
    LedgerService ledger,
    NotificationService notifications,
    TimeProvider clock,
    ILogger<SplitService> logger)
{
    public static string PayInRunKey(Guid payInId) => $"payin:{payInId:N}";

    public async Task<SplitSettings> GetSettingsAsync(Guid userId, CancellationToken ct)
    {
        var s = await db.SplitSettings.SingleOrDefaultAsync(x => x.UserId == userId, ct);
        if (s is not null) return s;
        s = new SplitSettings { UserId = userId, UpdatedAt = clock.UtcNow() };
        db.SplitSettings.Add(s);
        await db.SaveChangesAsync(ct);
        return s;
    }

    /// <summary>Split one pay-in. Safe to call any number of times: only the first call does anything.</summary>
    public async Task<RunOutcome> RunForPayInAsync(Guid payInId, SplitTrigger trigger, CancellationToken ct)
    {
        var payIn = await db.PayIns.AsNoTracking().SingleAsync(p => p.Id == payInId, ct);
        return await ExecuteAsync(payIn.UserId, PayInRunKey(payIn.Id), SplitRunSource.PayIn, trigger,
            new InflowContext(payIn.Amount, payIn.SenderName), payIn.Id, availableCap: null, ct);
    }

    /// <summary>Split every pay-in that hasn't been split yet (e.g. "Run now" instead of waiting for pay day).</summary>
    public async Task<List<RunOutcome>> RunPendingAsync(Guid userId, SplitTrigger trigger, CancellationToken ct)
    {
        var pending = await PendingPayInsQuery(userId).OrderBy(p => p.PaidAt).Select(p => p.Id).ToListAsync(ct);
        var outcomes = new List<RunOutcome>();
        foreach (var id in pending)
        {
            db.ChangeTracker.Clear();
            outcomes.Add(await RunForPayInAsync(id, trigger, ct));
        }
        return outcomes;
    }

    /// <summary>
    /// Split money that is already sitting in the collection account (the user's choice).
    /// The client's Idempotency-Key makes a double-click or network retry harmless.
    /// </summary>
    public async Task<RunOutcome> RunAvailableBalanceAsync(Guid userId, long? amount, string idempotencyKey, CancellationToken ct)
    {
        var collection = await ledger.GetUserAccountAsync(userId, LedgerAccountType.Collection, ct);
        var use = Math.Min(amount ?? collection.Balance, collection.Balance);
        if (use <= 0)
            throw AppException.BadRequest("no_balance", "There's no money in your collection account to split.");
        db.ChangeTracker.Clear();
        return await ExecuteAsync(userId, $"manual:{idempotencyKey}", SplitRunSource.AvailableBalance, SplitTrigger.Manual,
            new InflowContext(use, null), null, availableCap: use, ct);
    }

    public IQueryable<PayIn> PendingPayInsQuery(Guid userId) =>
        db.PayIns.Where(p => p.UserId == userId && !db.SplitRuns.Any(r => r.PayInId == p.Id));

    private async Task<RunOutcome> ExecuteAsync(Guid userId, string runKey, SplitRunSource source, SplitTrigger trigger,
        InflowContext inflow, Guid? payInId, long? availableCap, CancellationToken ct)
    {
        var existing = await db.SplitRuns.AsNoTracking().FirstOrDefaultAsync(r => r.UserId == userId && r.RunKey == runKey, ct);
        if (existing is not null)
            return new RunOutcome(RunOutcomeKind.AlreadyRan, existing, "This money has already been split.");

        var user = await db.Users.AsNoTracking().SingleAsync(u => u.Id == userId, ct);
        if (user.IsFrozen)
            return new RunOutcome(RunOutcomeKind.NotEligible, null, "This account is frozen. Please contact support.");
        if (user.KycStatus != KycStatus.Verified)
            return new RunOutcome(RunOutcomeKind.NotEligible, null, "Verify your identity before PaySplit can send money.");

        var now = clock.UtcNow();
        var cycleKey = PayCycle.KeyFor(now);
        var settings = await GetSettingsAsync(userId, ct);
        var collection = await ledger.GetUserAccountAsync(userId, LedgerAccountType.Collection, ct);
        var inTransit = await ledger.GetUserAccountAsync(userId, LedgerAccountType.InTransit, ct);
        var available = Math.Min(collection.Balance, availableCap ?? long.MaxValue);

        var rules = await LoadActiveRulesAsync(userId, ct);
        var used = await AllocatedThisMonthAsync(userId, cycleKey, ct);
        var plan = SplitCalculator.Plan(inflow, available, rules.Select(r => ToInput(r, used.GetValueOrDefault(r.Id))), settings.InsufficientFundsPolicy);

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var run = new SplitRun
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            RunKey = runKey,
            Source = source,
            PayInId = payInId,
            CycleKey = cycleKey,
            Trigger = trigger,
            BaseAmount = plan.BaseAmount,
            SenderName = inflow.SenderName,
            AvailableAmount = plan.AvailableAmount,
            AllocatedAmount = plan.AllocatedAmount,
            LeftoverAmount = plan.LeftoverAmount,
            Note = plan.Note,
            CreatedAt = now,
        };
        db.SplitRuns.Add(run);

        var rulesById = rules.ToDictionary(r => r.Id);
        foreach (var a in plan.Allocations)
        {
            var rule = rulesById[a.Rule.RuleId];
            var alloc = new SplitAllocation
            {
                Id = Guid.NewGuid(),
                SplitRunId = run.Id,
                RuleId = rule.Id,
                RuleName = rule.Name,
                AmountType = rule.AmountType,
                FixedAmount = rule.FixedAmount,
                PercentageBasisPoints = rule.PercentageBasisPoints,
                ExecutionMode = rule.ExecutionMode,
                DestinationType = rule.DestinationType,
                BeneficiaryId = rule.BeneficiaryId,
                SavingsWalletId = rule.SavingsWalletId,
                DestinationLabel = a.Rule.DestinationLabel,
                Priority = rule.Priority,
                Amount = a.Amount,
                Note = a.Note,
            };
            run.Allocations.Add(alloc);

            if (!a.Allocated)
            {
                alloc.Status = AllocationStatus.Skipped;
                continue;
            }

            if (rule.DestinationType == RuleDestinationType.Savings)
            {
                var wallet = rule.SavingsWallet!;
                await ledger.MoveAsync(collection.Id, wallet.LedgerAccountId, a.Amount,
                    $"split:{run.Id}:{alloc.Id}", LedgerTransactionType.SavingsAllocation, userId,
                    $"{rule.Name} → {wallet.Name}", ct, splitRunId: run.Id, savingsWalletId: wallet.Id);
                alloc.Status = AllocationStatus.Succeeded;
            }
            else
            {
                var b = rule.Beneficiary!;
                var transfer = new Transfer
                {
                    Id = Guid.NewGuid(),
                    UserId = userId,
                    Reference = $"PST{alloc.Id:N}",
                    AttemptNumber = 1,
                    SplitRunId = run.Id,
                    SplitAllocationId = alloc.Id,
                    BeneficiaryId = b.Id,
                    DestinationAccountName = b.AccountName,
                    DestinationAccountNumber = b.AccountNumber,
                    DestinationBankCode = b.BankCode,
                    DestinationBankName = b.BankName,
                    Narration = Truncate(string.IsNullOrWhiteSpace(b.Narration) ? $"PaySplit {rule.Name}" : b.Narration!, 60),
                    Amount = a.Amount,
                    Status = TransferStatus.Pending,
                    NextActionAt = now,
                    CreatedAt = now,
                };
                transfer.ProviderReference = $"{transfer.Reference}-1";
                db.Transfers.Add(transfer);

                await ledger.MoveAsync(collection.Id, inTransit.Id, a.Amount,
                    $"transfer-hold:{transfer.Id}", LedgerTransactionType.TransferHold, userId,
                    $"{rule.Name} → {b.Nickname}", ct, splitRunId: run.Id, transferId: transfer.Id);

                alloc.TransferId = transfer.Id;
                alloc.Status = AllocationStatus.Processing;
            }
        }

        var what = source == SplitRunSource.PayIn
            ? $"your {MoneyFormat.Naira(inflow.Amount)} inflow" + (inflow.SenderName is null ? "" : $" from {inflow.SenderName}")
            : $"{MoneyFormat.Naira(inflow.Amount)} from your balance";

        if (run.Allocations.Any(x => x.Status == AllocationStatus.Processing))
        {
            run.Status = SplitRunStatus.Processing;
            await notifications.NotifyAsync(userId, NotificationType.SplitCompleted, "Your split has started",
                $"Splitting {what}: {MoneyFormat.Naira(plan.AllocatedAmount)} is on its way to your destinations.", $"/splits/{run.Id}", email: false, ct: ct);
        }
        else if (plan.AllocatedAmount == 0)
        {
            run.Status = SplitRunStatus.Skipped;
            run.CompletedAt = now;
            await notifications.NotifyAsync(userId, NotificationType.SplitSkipped, "Nothing was split",
                $"{plan.Note ?? "No rule applied."} The money stays in your collection account.", $"/splits/{run.Id}",
                email: source == SplitRunSource.PayIn && plan.Allocations.Any(x => x.Applies), ct: ct);
        }
        else
        {
            run.Status = SplitRunStatus.Completed;
            run.CompletedAt = now;
            await notifications.NotifyAsync(userId, NotificationType.SplitCompleted, "Split completed",
                SummaryText(run), $"/splits/{run.Id}", ct: ct);
        }

        try
        {
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            // Another trigger (webhook, scheduler, button) split this first. That's fine.
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            var winner = await db.SplitRuns.AsNoTracking().FirstOrDefaultAsync(r => r.UserId == userId && r.RunKey == runKey, ct);
            if (winner is null) throw;
            return new RunOutcome(RunOutcomeKind.AlreadyRan, winner, "This money has already been split.");
        }
        catch (DbUpdateConcurrencyException)
        {
            // A balance changed under us (e.g. another pay-in landed). Nothing was saved; retry is safe.
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            throw AppException.Conflict("balance_changed", "Your balance changed while the split was starting. Please try again.");
        }

        logger.LogInformation("Split {RunId} ({RunKey}) for {UserId}: {Status}, allocated {Allocated} of {Available}",
            run.Id, runKey, userId, run.Status, run.AllocatedAmount, run.AvailableAmount);
        return new RunOutcome(RunOutcomeKind.Started, run, null);
    }

    /// <summary>Called when a transfer reaches a final state. Closes the run once every allocation is final.</summary>
    public async Task RefreshRunStatusAsync(Guid runId, CancellationToken ct)
    {
        var run = await db.SplitRuns.Include(r => r.Allocations).SingleOrDefaultAsync(r => r.Id == runId, ct);
        if (run is null || run.Status != SplitRunStatus.Processing) return;
        if (run.Allocations.Any(a => a.Status is AllocationStatus.Pending or AllocationStatus.Processing)) return;

        var anyFailed = run.Allocations.Any(a => a.Status == AllocationStatus.Failed);
        run.Status = anyFailed ? SplitRunStatus.CompletedWithFailures : SplitRunStatus.Completed;
        run.CompletedAt = clock.UtcNow();

        if (anyFailed)
            await notifications.NotifyAsync(run.UserId, NotificationType.SplitCompletedWithFailures, "Split finished with problems",
                SummaryText(run) + " Money from failed transfers is back in your collection account.", $"/splits/{run.Id}", ct: ct);
        else
            await notifications.NotifyAsync(run.UserId, NotificationType.SplitCompleted, "Split completed", SummaryText(run), $"/splits/{run.Id}", ct: ct);
    }

    /// <summary>
    /// Preview for the rule builder and dashboard. With no income given, uses the salary baseline
    /// (expected income, else last month's inflow). Conditions are assumed met so the whole plan shows.
    /// </summary>
    public async Task<SplitPlan> PreviewAsync(Guid userId, long? income, string? sender, CancellationToken ct)
    {
        var settings = await GetSettingsAsync(userId, ct);
        var baseAmount = income ?? await BaselineAsync(userId, settings, ct);
        var rules = await LoadActiveRulesAsync(userId, ct);
        var inflow = new InflowContext(baseAmount, sender, IsPreview: income is null || sender is null);
        return SplitCalculator.Plan(inflow, baseAmount, rules.Select(r => ToInput(r, 0)), settings.InsufficientFundsPolicy);
    }

    /// <summary>Monthly salary baseline: what the user told us, else what came in last month with money.</summary>
    public async Task<long> BaselineAsync(Guid userId, SplitSettings settings, CancellationToken ct)
    {
        if (settings.ExpectedIncome is > 0) return settings.ExpectedIncome.Value;
        var lastKey = await db.PayIns.Where(p => p.UserId == userId).OrderByDescending(p => p.PaidAt).Select(p => p.CycleKey).FirstOrDefaultAsync(ct);
        if (lastKey is null) return 0;
        return await db.PayIns.Where(p => p.UserId == userId && p.CycleKey == lastKey).SumAsync(p => p.Amount, ct);
    }

    /// <summary>Per rule: money moved (or on its way) this month. Failed/refunded transfers don't count.</summary>
    public async Task<Dictionary<Guid, long>> AllocatedThisMonthAsync(Guid userId, string cycleKey, CancellationToken ct) =>
        await db.SplitAllocations
            .Where(a => a.RuleId != null && a.SplitRun!.UserId == userId && a.SplitRun.CycleKey == cycleKey
                        && (a.Status == AllocationStatus.Succeeded || a.Status == AllocationStatus.Processing || a.Status == AllocationStatus.Pending))
            .GroupBy(a => a.RuleId!.Value)
            .Select(g => new { RuleId = g.Key, Total = g.Sum(a => a.Amount) })
            .ToDictionaryAsync(x => x.RuleId, x => x.Total, ct);

    private async Task<List<SplitRule>> LoadActiveRulesAsync(Guid userId, CancellationToken ct) =>
        await db.SplitRules
            .Include(r => r.Beneficiary)
            .Include(r => r.SavingsWallet)
            .Where(r => r.UserId == userId && r.IsActive)
            .Where(r => (r.DestinationType == RuleDestinationType.Beneficiary && r.Beneficiary != null && !r.Beneficiary.IsDeleted)
                     || (r.DestinationType == RuleDestinationType.Savings && r.SavingsWallet != null && !r.SavingsWallet.IsArchived))
            .ToListAsync(ct);

    public static string DestinationLabel(SplitRule r) =>
        r.DestinationType == RuleDestinationType.Beneficiary
            ? $"{r.Beneficiary?.Nickname} ({r.Beneficiary?.BankName})"
            : $"{r.SavingsWallet?.Name} (wallet)";

    internal static RuleInput ToInput(SplitRule r, long allocatedThisMonth) => new(
        r.Id, r.Name, r.Priority, r.AmountType, r.FixedAmount, r.PercentageBasisPoints, r.DestinationType,
        r.DestinationType == RuleDestinationType.Beneficiary ? r.BeneficiaryId : r.SavingsWalletId,
        DestinationLabel(r), r.CreatedAt,
        r.Condition, r.ConditionMinAmount, r.ConditionSenderName, r.ExecutionMode, r.MonthlyTargetAmount, allocatedThisMonth);

    private static string SummaryText(SplitRun run)
    {
        var ok = run.Allocations.Where(a => a.Status == AllocationStatus.Succeeded).Sum(a => a.Amount);
        var failed = run.Allocations.Count(a => a.Status == AllocationStatus.Failed);
        var text = $"{MoneyFormat.Naira(ok)} was split from {MoneyFormat.Naira(run.BaseAmount)}.";
        if (failed > 0) text += $" {failed} transfer(s) failed.";
        if (run.LeftoverAmount > 0) text += $" {MoneyFormat.Naira(run.LeftoverAmount)} stays in your collection account.";
        return text;
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];

    /// <summary>A duplicate key: SQLite error 19, or Postgres SQLSTATE 23505.</summary>
    internal static bool IsUniqueViolation(DbUpdateException ex) => ex.InnerException switch
    {
        SqliteException { SqliteErrorCode: 19 } => true,
        Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation } => true,
        _ => false,
    };
}
