using PaySplit.Api.Common;
using PaySplit.Api.Domain;

namespace PaySplit.Api.Services;

public record RuleInput(
    Guid RuleId,
    string Name,
    int Priority,
    RuleAmountType AmountType,
    long? FixedAmount,
    int? PercentageBasisPoints,
    RuleDestinationType DestinationType,
    Guid? DestinationId,
    string DestinationLabel,
    DateTime CreatedAt,
    RuleCondition Condition = RuleCondition.EveryInflow,
    long? ConditionMinAmount = null,
    string? ConditionSenderName = null,
    RuleExecutionMode ExecutionMode = RuleExecutionMode.AsMoneyComesIn,
    long? MonthlyTargetAmount = null,
    // Already moved by this rule this calendar month (counts toward MonthlyTarget).
    long AllocatedThisMonth = 0);

/// <summary>The money being split.</summary>
/// <param name="Amount">The inflow (or chosen balance) the rules apply to.</param>
/// <param name="SenderName">Sender's account name, if known. Needed for FromSender rules.</param>
/// <param name="IsPreview">Previews assume every condition is met, to show the full monthly plan.</param>
public record InflowContext(long Amount, string? SenderName, bool IsPreview = false);

/// <param name="Applies">False when the rule's condition doesn't match this inflow (it's not "skipped", it just doesn't apply).</param>
public record AllocationResult(RuleInput Rule, long Amount, bool Allocated, bool Applies, string? Note);

public record SplitPlan(
    long BaseAmount,
    long AvailableAmount,
    IReadOnlyList<AllocationResult> Allocations,
    long AllocatedAmount,
    long LeftoverAmount,
    bool NothingAllocated,
    string? Note);

/// <summary>
/// Pure split maths. No database, no clock: easy to test and reason about.
///
///  1. A rule applies if its condition matches the inflow (every inflow / minimum amount / named sender).
///  2. Its amount is the fixed amount, or a percentage of the inflow rounded DOWN to the kobo.
///  3. MonthlyTarget rules are capped at (target - already allocated this month).
///  4. Rules run in Priority order; a rule is only allocated if it fits in what's left (or, with SkipCycle,
///     nothing is allocated unless everything fits).
///  5. Whatever isn't allocated (including rounding remainders) stays in the collection account.
/// Invariant: AllocatedAmount + LeftoverAmount == AvailableAmount, always.
/// </summary>
public static class SplitCalculator
{
    public const int MaxBasisPoints = 10_000;

    public static long PercentageOf(long baseAmount, int basisPoints)
    {
        if (baseAmount < 0) throw new ArgumentOutOfRangeException(nameof(baseAmount));
        if (basisPoints is < 0 or > MaxBasisPoints) throw new ArgumentOutOfRangeException(nameof(basisPoints));
        // Int128 so very large amounts can never overflow; integer division rounds down.
        return (long)((Int128)baseAmount * basisPoints / MaxBasisPoints);
    }

    public static long RawAmountFor(RuleInput rule, long inflowAmount) => rule.AmountType switch
    {
        RuleAmountType.Fixed => rule.FixedAmount ?? 0,
        RuleAmountType.Percentage => PercentageOf(inflowAmount, rule.PercentageBasisPoints ?? 0),
        _ => 0,
    };

    /// <returns>null if the rule applies, otherwise a short reason.</returns>
    public static string? WhyNotApplicable(RuleInput rule, InflowContext inflow)
    {
        if (inflow.IsPreview) return null;
        return rule.Condition switch
        {
            RuleCondition.MinimumAmount when inflow.Amount < (rule.ConditionMinAmount ?? 0) =>
                $"Only applies to inflows of {MoneyFormat.Naira(rule.ConditionMinAmount ?? 0)} or more.",
            RuleCondition.FromSender when !SenderMatches(rule.ConditionSenderName, inflow.SenderName) =>
                $"Only applies to money from {rule.ConditionSenderName}.",
            _ => null,
        };
    }

    public static SplitPlan Plan(InflowContext inflow, long availableAmount, IEnumerable<RuleInput> rules, InsufficientFundsPolicy policy)
    {
        if (availableAmount < 0) throw new ArgumentOutOfRangeException(nameof(availableAmount));
        if (inflow.Amount < 0) throw new ArgumentOutOfRangeException(nameof(inflow));

        var ordered = rules.OrderBy(r => r.Priority).ThenBy(r => r.CreatedAt).ThenBy(r => r.RuleId).ToList();
        if (ordered.Count == 0)
            return new SplitPlan(inflow.Amount, availableAmount, [], 0, availableAmount, true, "You have no active split rules.");

        // Step 1-3: what each rule wants from this inflow.
        var wanted = new List<(RuleInput Rule, long Amount, bool Applies, string? Note)>(ordered.Count);
        foreach (var rule in ordered)
        {
            var reason = WhyNotApplicable(rule, inflow);
            if (reason is not null) { wanted.Add((rule, 0, false, reason)); continue; }

            var amount = RawAmountFor(rule, inflow.Amount);
            string? note = null;
            if (rule.ExecutionMode == RuleExecutionMode.MonthlyTarget && rule.MonthlyTargetAmount is { } target)
            {
                var room = Math.Max(0, target - (inflow.IsPreview ? 0 : rule.AllocatedThisMonth));
                if (room == 0) { wanted.Add((rule, 0, false, "Monthly target already reached.")); continue; }
                if (amount > room) { amount = room; note = "Capped at the rest of this month's target."; }
            }
            wanted.Add((rule, amount, true, note));
        }

        var applicable = wanted.Where(w => w.Applies).ToList();
        if (applicable.Count == 0)
            return new SplitPlan(inflow.Amount, availableAmount,
                wanted.Select(w => new AllocationResult(w.Rule, 0, false, false, w.Note)).ToList(),
                0, availableAmount, true, "No rule applies to this inflow.");

        if (availableAmount == 0)
            return new SplitPlan(inflow.Amount, 0,
                wanted.Select(w => new AllocationResult(w.Rule, w.Amount, false, w.Applies, w.Applies ? "No money available." : w.Note)).ToList(),
                0, 0, true, "No money in the collection account.");

        var totalWanted = applicable.Sum(w => w.Amount);
        if (policy == InsufficientFundsPolicy.SkipCycle && totalWanted > availableAmount)
            return new SplitPlan(inflow.Amount, availableAmount,
                wanted.Select(w => new AllocationResult(w.Rule, w.Amount, false, w.Applies,
                    w.Applies ? "Skipped: not enough money for every rule." : w.Note)).ToList(),
                0, availableAmount, true,
                $"Skipped: your rules need {MoneyFormat.Naira(totalWanted)} but only {MoneyFormat.Naira(availableAmount)} is available.");

        // Step 4: fit in priority order.
        var remaining = availableAmount;
        var results = new List<AllocationResult>(wanted.Count);
        foreach (var (rule, amount, applies, note) in wanted)
        {
            if (!applies)
                results.Add(new AllocationResult(rule, 0, false, false, note));
            else if (amount <= 0)
                results.Add(new AllocationResult(rule, 0, false, true, "Amount works out to zero."));
            else if (amount > remaining)
                results.Add(new AllocationResult(rule, amount, false, true,
                    $"Skipped: needed {MoneyFormat.Naira(amount)}, only {MoneyFormat.Naira(remaining)} left."));
            else
            {
                remaining -= amount;
                results.Add(new AllocationResult(rule, amount, true, true, note));
            }
        }

        var allocated = availableAmount - remaining;
        var anySkipped = results.Any(r => r.Applies && !r.Allocated && r.Amount > 0);
        return new SplitPlan(inflow.Amount, availableAmount, results, allocated, remaining, allocated == 0,
            anySkipped ? "Some rules were skipped because there wasn't enough money." : null);
    }

    /// <summary>
    /// Sender match for FromSender rules: case-insensitive, ignores punctuation and word order,
    /// and every word the user typed must appear in the sender's account name.
    /// "Acme Ltd" matches "ACME LIMITED NIG LTD"; "John Doe" matches "DOE JOHN".
    /// </summary>
    public static bool SenderMatches(string? expected, string? actual)
    {
        if (string.IsNullOrWhiteSpace(expected) || string.IsNullOrWhiteSpace(actual)) return false;
        var want = Tokens(expected);
        var have = Tokens(actual).ToHashSet();
        return want.Count > 0 && want.All(have.Contains);
    }

    private static List<string> Tokens(string s) =>
        new string(s.ToUpperInvariant().Select(c => char.IsLetterOrDigit(c) ? c : ' ').ToArray())
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(t => t.Length >= 2)
            .Distinct()
            .ToList();
}

/// <summary>Months in Nigerian time. Key format: "2026-12".</summary>
public static class PayCycle
{
    public static string KeyFor(DateTime utc) => AppTime.ToLagos(utc).ToString("yyyy-MM");

    public static bool PayDayReached(int payDay, DateTime utc) => AppTime.ToLagos(utc).Day >= payDay;

    /// <summary>Pay day in the month containing <paramref name="utc"/>, as a Lagos-local date.</summary>
    public static DateOnly PayDateInMonth(int payDay, DateTime utc)
    {
        var lagos = AppTime.ToLagos(utc);
        return new DateOnly(lagos.Year, lagos.Month, Math.Min(payDay, DateTime.DaysInMonth(lagos.Year, lagos.Month)));
    }

    /// <summary>The next pay day on or after today (Lagos).</summary>
    public static DateOnly NextPayDate(int payDay, DateTime utc)
    {
        var today = DateOnly.FromDateTime(AppTime.ToLagos(utc));
        var thisMonth = PayDateInMonth(payDay, utc);
        if (thisMonth >= today) return thisMonth;
        var next = thisMonth.AddMonths(1);
        return new DateOnly(next.Year, next.Month, Math.Min(payDay, DateTime.DaysInMonth(next.Year, next.Month)));
    }

    public static string NextKey(string key) =>
        DateOnly.ParseExact(key + "-01", "yyyy-MM-dd").AddMonths(1).ToString("yyyy-MM");
}
