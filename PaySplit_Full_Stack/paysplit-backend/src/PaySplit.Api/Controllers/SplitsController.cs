using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using PaySplit.Api.Common;
using PaySplit.Api.Contracts;
using PaySplit.Api.Data;
using PaySplit.Api.Domain;
using PaySplit.Api.Services;

namespace PaySplit.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/split-rules")]
public class SplitRulesController(AppDbContext db, SplitService splits, TimeProvider clock) : ControllerBase
{
    private const int MaxRules = 30;

    /// <summary>All rules. Filter with status=active|paused, search by name or destination.</summary>
    [HttpGet]
    public async Task<ActionResult<List<SplitRuleDto>>> List([FromQuery] string? status, [FromQuery] string? search, CancellationToken ct)
    {
        var userId = User.GetUserId();
        var q = RulesQuery(userId);
        q = status?.ToLowerInvariant() switch
        {
            "active" => q.Where(r => r.IsActive),
            "paused" => q.Where(r => !r.IsActive),
            _ => q,
        };
        var rules = await q.OrderBy(r => r.Priority).ThenBy(r => r.CreatedAt).ToListAsync(ct);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            rules = rules.Where(r => r.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
                                     || SplitService.DestinationLabel(r).Contains(term, StringComparison.OrdinalIgnoreCase)).ToList();
        }
        var used = await splits.AllocatedThisMonthAsync(userId, PayCycle.KeyFor(clock.UtcNow()), ct);
        return rules.Select(r => r.ToDto(used.GetValueOrDefault(r.Id))).ToList();
    }

    /// <summary>The Split Rules page header: salary baseline, total allocated, remainder and the coloured bar.</summary>
    [HttpGet("overview")]
    public async Task<ActionResult<RulesOverviewDto>> Overview(CancellationToken ct)
    {
        var userId = User.GetUserId();
        var settings = await splits.GetSettingsAsync(userId, ct);
        var baseline = await splits.BaselineAsync(userId, settings, ct);
        var plan = await splits.PreviewAsync(userId, baseline, null, ct);
        var rules = await RulesQuery(userId).OrderBy(r => r.Priority).ThenBy(r => r.CreatedAt).ToListAsync(ct);
        var used = await splits.AllocatedThisMonthAsync(userId, PayCycle.KeyFor(clock.UtcNow()), ct);
        return new RulesOverviewDto(baseline, plan.AllocatedAmount, plan.LeftoverAmount, Mappers.Percent(plan.AllocatedAmount, baseline),
            plan.Allocations.Where(a => a.Allocated).Select(a => a.ToLine()).ToList(),
            rules.Select(r => r.ToDto(used.GetValueOrDefault(r.Id))).ToList());
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<SplitRuleDto>> Get(Guid id, CancellationToken ct)
    {
        var rule = await FindAsync(id, ct);
        return rule.ToDto(await UsedAsync(rule, ct));
    }

    [HttpPost]
    public async Task<ActionResult<SplitRuleDto>> Create(SplitRuleRequest req, CancellationToken ct)
    {
        var userId = User.GetUserId();
        if (await db.SplitRules.CountAsync(r => r.UserId == userId, ct) >= MaxRules)
            throw AppException.BadRequest("too_many_rules", $"You can have up to {MaxRules} rules.");

        var now = clock.UtcNow();
        var rule = new SplitRule { Id = Guid.NewGuid(), UserId = userId, CreatedAt = now };
        await ApplyAsync(rule, req, ct);
        rule.Priority = req.Priority ?? ((await db.SplitRules.Where(r => r.UserId == userId).MaxAsync(r => (int?)r.Priority, ct) ?? -1) + 1);
        db.SplitRules.Add(rule);
        await db.SaveChangesAsync(ct);
        return CreatedAtAction(nameof(Get), new { id = rule.Id }, rule.ToDto(0));
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<SplitRuleDto>> Update(Guid id, SplitRuleRequest req, CancellationToken ct)
    {
        var rule = await FindAsync(id, ct);
        await ApplyAsync(rule, req, ct);
        if (req.Priority is { } p) rule.Priority = p;
        await db.SaveChangesAsync(ct);
        return rule.ToDto(await UsedAsync(rule, ct));
    }

    [HttpPost("{id:guid}/pause")]
    public Task<ActionResult<SplitRuleDto>> Pause(Guid id, CancellationToken ct) => SetActiveAsync(id, false, ct);

    [HttpPost("{id:guid}/resume")]
    public Task<ActionResult<SplitRuleDto>> Resume(Guid id, CancellationToken ct) => SetActiveAsync(id, true, ct);

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var rule = await FindAsync(id, ct);
        db.SplitRules.Remove(rule); // past splits keep a snapshot, so history is unaffected
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    /// <summary>Send every rule id in the order they should run (drag and drop).</summary>
    [HttpPut("order")]
    public async Task<ActionResult<List<SplitRuleDto>>> Reorder(ReorderRulesRequest req, CancellationToken ct)
    {
        var userId = User.GetUserId();
        var rules = await RulesQuery(userId, tracked: true).ToListAsync(ct);
        if (req.RuleIds.Count != rules.Count || req.RuleIds.Distinct().Count() != rules.Count || rules.Any(r => !req.RuleIds.Contains(r.Id)))
            throw AppException.BadRequest("invalid_order", "Send every rule id exactly once.");

        var now = clock.UtcNow();
        for (var i = 0; i < req.RuleIds.Count; i++)
        {
            var r = rules.Single(x => x.Id == req.RuleIds[i]);
            r.Priority = i;
            r.UpdatedAt = now;
        }
        await db.SaveChangesAsync(ct);
        var used = await splits.AllocatedThisMonthAsync(userId, PayCycle.KeyFor(now), ct);
        return rules.OrderBy(r => r.Priority).Select(r => r.ToDto(used.GetValueOrDefault(r.Id))).ToList();
    }

    /// <summary>
    /// Live preview for the rule builder. No income = the salary baseline.
    /// Pass sender to check FromSender conditions; without it, every condition is assumed met.
    /// </summary>
    [HttpGet("preview")]
    public async Task<ActionResult<SplitPreviewDto>> Preview([FromQuery] long? income, [FromQuery] string? sender, CancellationToken ct)
    {
        if (income is < 0) throw AppException.BadRequest("invalid_income", "Income can't be negative.");
        var plan = await splits.PreviewAsync(User.GetUserId(), income, sender, ct);
        return plan.ToDto();
    }

    private async Task<ActionResult<SplitRuleDto>> SetActiveAsync(Guid id, bool active, CancellationToken ct)
    {
        var rule = await FindAsync(id, ct);
        if (active && rule.IsActive is false)
        {
            if (rule.DestinationType == RuleDestinationType.Beneficiary && rule.Beneficiary is { IsDeleted: true })
                throw AppException.Conflict("destination_removed", "This rule's beneficiary was removed. Edit the rule to pick another.");
            if (rule.DestinationType == RuleDestinationType.Savings && rule.SavingsWallet is { IsArchived: true })
                throw AppException.Conflict("destination_removed", "This rule's wallet was removed. Edit the rule to pick another.");
            if (rule.AmountType == RuleAmountType.Percentage && rule.Condition == RuleCondition.EveryInflow)
                await EnsurePercentTotalAsync(rule.UserId, rule.Id, rule.PercentageBasisPoints ?? 0, ct);
        }
        rule.IsActive = active;
        rule.UpdatedAt = clock.UtcNow();
        await db.SaveChangesAsync(ct);
        return rule.ToDto(await UsedAsync(rule, ct));
    }

    private async Task ApplyAsync(SplitRule rule, SplitRuleRequest req, CancellationToken ct)
    {
        var userId = rule.UserId;
        rule.Name = req.Name.Trim();
        rule.DestinationType = req.DestinationType;
        rule.AmountType = req.AmountType;
        rule.IsActive = req.IsActive;
        rule.UpdatedAt = clock.UtcNow();

        // Destination
        if (req.DestinationType == RuleDestinationType.Beneficiary)
        {
            if (req.BeneficiaryId is not { } bid || req.SavingsWalletId is not null)
                throw AppException.BadRequest("invalid_destination", "Choose one beneficiary for this rule.");
            rule.Beneficiary = await db.Beneficiaries.SingleOrDefaultAsync(b => b.Id == bid && b.UserId == userId && !b.IsDeleted, ct)
                               ?? throw AppException.BadRequest("invalid_destination", "That beneficiary doesn't exist.");
            rule.BeneficiaryId = bid;
            rule.SavingsWalletId = null;
            rule.SavingsWallet = null;
        }
        else
        {
            if (req.SavingsWalletId is not { } wid || req.BeneficiaryId is not null)
                throw AppException.BadRequest("invalid_destination", "Choose one wallet for this rule.");
            rule.SavingsWallet = await db.SavingsWallets.Include(w => w.LedgerAccount)
                                     .SingleOrDefaultAsync(w => w.Id == wid && w.UserId == userId && !w.IsArchived, ct)
                                 ?? throw AppException.BadRequest("invalid_destination", "That wallet doesn't exist.");
            rule.SavingsWalletId = wid;
            rule.BeneficiaryId = null;
            rule.Beneficiary = null;
        }

        // Amount
        if (req.AmountType == RuleAmountType.Fixed)
        {
            if (req.FixedAmount is not > 0 || req.PercentageBasisPoints is not null)
                throw AppException.BadRequest("invalid_amount", "Enter a fixed amount greater than zero.");
            rule.FixedAmount = req.FixedAmount;
            rule.PercentageBasisPoints = null;
        }
        else
        {
            if (req.PercentageBasisPoints is not (> 0 and <= SplitCalculator.MaxBasisPoints) || req.FixedAmount is not null)
                throw AppException.BadRequest("invalid_amount", "Enter a percentage between 0.01% and 100%.");
            rule.PercentageBasisPoints = req.PercentageBasisPoints;
            rule.FixedAmount = null;
        }

        // Qualifying-inflow condition
        rule.Condition = req.Condition;
        switch (req.Condition)
        {
            case RuleCondition.MinimumAmount:
                if (req.ConditionMinAmount is not > 0)
                    throw AppException.BadRequest("invalid_condition", "Enter the minimum inflow amount for this rule.");
                rule.ConditionMinAmount = req.ConditionMinAmount;
                rule.ConditionSenderName = null;
                break;
            case RuleCondition.FromSender:
                var sender = req.ConditionSenderName?.Trim();
                if (string.IsNullOrWhiteSpace(sender) || sender.Length < 2)
                    throw AppException.BadRequest("invalid_condition", "Enter the sender's name as it appears on their bank account.");
                rule.ConditionSenderName = sender;
                rule.ConditionMinAmount = null;
                break;
            default:
                rule.ConditionMinAmount = null;
                rule.ConditionSenderName = null;
                break;
        }

        // Execution mode
        rule.ExecutionMode = req.ExecutionMode;
        if (req.ExecutionMode == RuleExecutionMode.MonthlyTarget)
        {
            if (req.MonthlyTargetAmount is not > 0)
                throw AppException.BadRequest("invalid_mode", "Enter the monthly target amount for this rule.");
            if (rule.AmountType == RuleAmountType.Fixed && rule.FixedAmount > req.MonthlyTargetAmount)
                throw AppException.BadRequest("invalid_mode", "The fixed amount can't be more than the monthly target.");
            rule.MonthlyTargetAmount = req.MonthlyTargetAmount;
        }
        else
        {
            rule.MonthlyTargetAmount = null;
        }

        // Percentages that apply to every inflow can't add up to more than 100%.
        if (rule.IsActive && rule.AmountType == RuleAmountType.Percentage && rule.Condition == RuleCondition.EveryInflow)
            await EnsurePercentTotalAsync(userId, rule.Id, rule.PercentageBasisPoints!.Value, ct);
    }

    private async Task EnsurePercentTotalAsync(Guid userId, Guid ruleId, int basisPoints, CancellationToken ct)
    {
        var others = await db.SplitRules
            .Where(r => r.UserId == userId && r.Id != ruleId && r.IsActive
                        && r.AmountType == RuleAmountType.Percentage && r.Condition == RuleCondition.EveryInflow)
            .SumAsync(r => r.PercentageBasisPoints ?? 0, ct);
        if (others + basisPoints > SplitCalculator.MaxBasisPoints)
            throw AppException.BadRequest("percent_over_100",
                $"Your active percentage rules would add up to {(others + basisPoints) / 100.0:0.##}%. The total can't be more than 100%.");
    }

    private IQueryable<SplitRule> RulesQuery(Guid userId, bool tracked = false)
    {
        var q = db.SplitRules.Include(r => r.Beneficiary).Include(r => r.SavingsWallet).Where(r => r.UserId == userId);
        return tracked ? q : q.AsNoTracking();
    }

    private async Task<long> UsedAsync(SplitRule rule, CancellationToken ct) =>
        (await splits.AllocatedThisMonthAsync(rule.UserId, PayCycle.KeyFor(clock.UtcNow()), ct)).GetValueOrDefault(rule.Id);

    private async Task<SplitRule> FindAsync(Guid id, CancellationToken ct)
    {
        var userId = User.GetUserId();
        return await RulesQuery(userId, tracked: true).SingleOrDefaultAsync(r => r.Id == id, ct)
               ?? throw AppException.NotFound("Rule");
    }
}

[ApiController]
[Authorize]
[Route("api/split-settings")]
public class SplitSettingsController(AppDbContext db, SplitService splits, TimeProvider clock) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<SplitSettingsDto>> Get(CancellationToken ct) => ToDto(await splits.GetSettingsAsync(User.GetUserId(), ct));

    [HttpPut]
    public async Task<ActionResult<SplitSettingsDto>> Update(UpdateSplitSettingsRequest req, CancellationToken ct)
    {
        var s = await splits.GetSettingsAsync(User.GetUserId(), ct);
        s.AutoRun = req.AutoRun;
        s.TriggerMode = req.TriggerMode;
        s.PayDay = req.PayDay;
        s.InsufficientFundsPolicy = req.InsufficientFundsPolicy;
        s.ExpectedIncome = req.ExpectedIncome;
        if (req.EmployerName is not null)
            s.EmployerName = string.IsNullOrWhiteSpace(req.EmployerName) ? null : req.EmployerName.Trim();
        s.UpdatedAt = clock.UtcNow();
        await db.SaveChangesAsync(ct);
        return ToDto(s);
    }

    private static SplitSettingsDto ToDto(SplitSettings s) => new(s.AutoRun, s.TriggerMode, s.PayDay, s.InsufficientFundsPolicy, s.ExpectedIncome, s.EmployerName);
}

[ApiController]
[Authorize]
[Route("api/splits")]
public class SplitsController(AppDbContext db, SplitService splits, InsightsService insights) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<PagedResult<SplitRunSummaryDto>>> History([FromQuery] int? page, [FromQuery] int? pageSize,
        [FromQuery] SplitRunStatus? status, CancellationToken ct)
    {
        var userId = User.GetUserId();
        var (p, size) = Paging.Normalize(page, pageSize);
        var q = db.SplitRuns.AsNoTracking().Where(r => r.UserId == userId);
        if (status is { } s) q = q.Where(r => r.Status == s);

        var total = await q.CountAsync(ct);
        var runs = await q.Include(r => r.Allocations).OrderByDescending(r => r.CreatedAt)
            .Skip((p - 1) * size).Take(size).ToListAsync(ct);
        return new PagedResult<SplitRunSummaryDto>(runs.Select(r => r.ToSummary()).ToList(), p, size, total);
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<SplitRunDetailDto>> Detail(Guid id, CancellationToken ct) =>
        await DetailAsync(db, User.GetUserId(), id, ct) ?? throw AppException.NotFound("Split");

    /// <summary>Next pay date, fund status, pay-ins waiting to be split, and the planned split.</summary>
    [HttpGet("upcoming")]
    public async Task<ActionResult<UpcomingSplitDto>> Upcoming(CancellationToken ct) =>
        await insights.UpcomingAsync(User.GetUserId(), ct);

    /// <summary>
    /// Run a split now.
    ///  - mode "PendingInflows" (default): split every pay-in still waiting (e.g. instead of waiting for pay day).
    ///    Each pay-in can only ever be split once.
    ///  - mode "AvailableBalance": split money already in the collection account. Send an Idempotency-Key header
    ///    so a double-click can't run it twice.
    /// </summary>
    [HttpPost("run")]
    [EnableRateLimiting("money")]
    public async Task<ActionResult<RunSplitResponse>> RunNow([FromBody] RunSplitRequest? req,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey, CancellationToken ct)
    {
        var userId = User.GetUserId();
        var mode = req?.Mode ?? "PendingInflows";
        List<RunOutcome> outcomes;

        if (string.Equals(mode, "AvailableBalance", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length > 64)
                throw AppException.BadRequest("idempotency_key_required", "Send an Idempotency-Key header (a new random id per button press).");
            outcomes = [await splits.RunAvailableBalanceAsync(userId, req?.Amount, idempotencyKey.Trim(), ct)];
        }
        else if (string.Equals(mode, "PendingInflows", StringComparison.OrdinalIgnoreCase))
        {
            outcomes = await splits.RunPendingAsync(userId, SplitTrigger.Manual, ct);
            if (outcomes.Count == 0)
                return new RunSplitResponse(0, 0, [], "There are no pay-ins waiting to be split.");
        }
        else throw AppException.BadRequest("invalid_mode", "Mode must be PendingInflows or AvailableBalance.");

        if (outcomes.FirstOrDefault(o => o.Kind == RunOutcomeKind.NotEligible) is { } blocked)
            throw AppException.Forbidden("not_eligible", blocked.Message!);

        var details = new List<SplitRunDetailDto>();
        foreach (var o in outcomes.Where(o => o.Run is not null))
            if (await DetailAsync(db, userId, o.Run!.Id, ct) is { } d) details.Add(d);

        var started = outcomes.Count(o => o.Kind == RunOutcomeKind.Started);
        var already = outcomes.Count(o => o.Kind == RunOutcomeKind.AlreadyRan);
        return new RunSplitResponse(started, already, details,
            started == 0 && already > 0 ? "This money has already been split." : null);
    }

    internal static async Task<SplitRunDetailDto?> DetailAsync(AppDbContext db, Guid userId, Guid id, CancellationToken ct)
    {
        var run = await db.SplitRuns.AsNoTracking().Include(r => r.Allocations)
            .SingleOrDefaultAsync(r => r.Id == id && r.UserId == userId, ct);
        if (run is null) return null;
        var transferIds = run.Allocations.Where(a => a.TransferId != null).Select(a => a.TransferId!.Value).ToList();
        var transfers = await db.Transfers.AsNoTracking().Where(t => transferIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, ct);

        var allocations = run.Allocations.OrderBy(a => a.Priority).Select(a => new AllocationDto(
            a.Id, a.RuleName, a.DestinationType, a.DestinationLabel, a.AmountType, a.FixedAmount, a.PercentageBasisPoints, a.ExecutionMode,
            a.Amount, a.Status, a.Note,
            a.TransferId is { } tid && transfers.TryGetValue(tid, out var t) ? t.ToDto() : null)).ToList();
        return new SplitRunDetailDto(run.ToSummary(), run.Note, allocations);
    }
}
