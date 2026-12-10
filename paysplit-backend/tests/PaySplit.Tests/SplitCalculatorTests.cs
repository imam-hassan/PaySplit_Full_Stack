using PaySplit.Api.Domain;
using PaySplit.Api.Services;

namespace PaySplit.Tests;

public class SplitCalculatorTests
{
    private static int _order;

    private static RuleInput Fixed(long naira, int priority = 0, RuleDestinationType dest = RuleDestinationType.Beneficiary) =>
        new(Guid.NewGuid(), $"fixed {naira}", priority, RuleAmountType.Fixed, naira * 100, null, dest, Guid.NewGuid(), "x",
            DateTime.UnixEpoch.AddSeconds(_order++));

    private static InflowContext In(long amount, string? sender = null) => new(amount, sender);

    private static RuleInput Percent(int basisPoints, int priority = 0) =>
        new(Guid.NewGuid(), $"{basisPoints}bp", priority, RuleAmountType.Percentage, null, basisPoints, RuleDestinationType.Beneficiary,
            Guid.NewGuid(), "x", DateTime.UnixEpoch.AddSeconds(_order++));

    [Fact]
    public void Example_from_the_brief_adds_up_exactly()
    {
        // ₦600,000 salary: 10% somewhere, ₦100,000 to mum, ₦50,000 to brother, ₦200,000 savings.
        var salary = 600_000_00L;
        var rules = new[]
        {
            Percent(1_000, priority: 0),
            Fixed(100_000, priority: 1),
            Fixed(50_000, priority: 2),
            Fixed(200_000, priority: 3, dest: RuleDestinationType.Savings),
        };

        var plan = SplitCalculator.Plan(In(salary), salary, rules, InsufficientFundsPolicy.PayInPriorityOrder);

        Assert.Equal(new[] { 60_000_00L, 100_000_00L, 50_000_00L, 200_000_00L }, plan.Allocations.Select(a => a.Amount));
        Assert.All(plan.Allocations, a => Assert.True(a.Allocated));
        Assert.Equal(410_000_00L, plan.AllocatedAmount);
        Assert.Equal(190_000_00L, plan.LeftoverAmount);
        Assert.Equal(plan.AvailableAmount, plan.AllocatedAmount + plan.LeftoverAmount);
    }

    [Fact]
    public void Percentages_round_down_and_the_kobo_stays_in_the_account()
    {
        // ₦1,000.01 split 33.33% / 33.33% / 33.34%. 33.33% of 100,001 kobo = 33,330.33 -> 33,330 kobo.
        var plan = SplitCalculator.Plan(In(100_001), 100_001, [Percent(3_333), Percent(3_333), Percent(3_334)], InsufficientFundsPolicy.PayInPriorityOrder);

        Assert.Equal(new[] { 33_330L, 33_330L, 33_340L }, plan.Allocations.Select(a => a.Amount));
        Assert.Equal(100_000L, plan.AllocatedAmount);
        Assert.Equal(1L, plan.LeftoverAmount); // the rounding kobo stays with the user
        Assert.Equal(100_001L, plan.AllocatedAmount + plan.LeftoverAmount);
    }

    [Fact]
    public void Priority_order_skips_rules_that_do_not_fit()
    {
        var plan = SplitCalculator.Plan(In(100_000_00), 120_000_00,
            [Fixed(100_000, 0), Fixed(50_000, 1), Fixed(15_000, 2)], InsufficientFundsPolicy.PayInPriorityOrder);

        Assert.True(plan.Allocations[0].Allocated);
        Assert.False(plan.Allocations[1].Allocated); // needs 50k, only 20k left
        Assert.True(plan.Allocations[2].Allocated);  // 15k fits in the 20k left
        Assert.Equal(115_000_00L, plan.AllocatedAmount);
        Assert.Equal(5_000_00L, plan.LeftoverAmount);
    }

    [Fact]
    public void Skip_cycle_policy_moves_nothing_when_money_is_short()
    {
        var plan = SplitCalculator.Plan(In(100_000_00), 100_000_00, [Fixed(80_000), Fixed(30_000)], InsufficientFundsPolicy.SkipCycle);

        Assert.True(plan.NothingAllocated);
        Assert.Equal(0, plan.AllocatedAmount);
        Assert.Equal(100_000_00L, plan.LeftoverAmount);
        Assert.All(plan.Allocations, a => Assert.False(a.Allocated));
    }

    [Fact]
    public void No_rules_or_no_money_is_a_skipped_cycle()
    {
        Assert.True(SplitCalculator.Plan(In(5_000), 5_000, [], InsufficientFundsPolicy.PayInPriorityOrder).NothingAllocated);
        Assert.True(SplitCalculator.Plan(In(5_000), 0, [Fixed(10)], InsufficientFundsPolicy.PayInPriorityOrder).NothingAllocated);
    }

    [Fact]
    public void Huge_amounts_do_not_overflow()
    {
        Assert.Equal(long.MaxValue / 2, SplitCalculator.PercentageOf(long.MaxValue, 5_000));
    }

    [Theory]
    [InlineData(1L, 1, 0L)]
    [InlineData(10_000L, 1, 1L)]
    [InlineData(999L, 5_000, 499L)]
    [InlineData(600_000_00L, 1_000, 60_000_00L)]
    public void PercentageOf_rounds_down(long baseAmount, int bp, long expected) =>
        Assert.Equal(expected, SplitCalculator.PercentageOf(baseAmount, bp));

    [Fact]
    public void Minimum_amount_rules_only_apply_to_big_enough_inflows()
    {
        var rule = Fixed(10_000) with { Condition = RuleCondition.MinimumAmount, ConditionMinAmount = 100_000_00 };

        var small = SplitCalculator.Plan(In(50_000_00), 50_000_00, [rule], InsufficientFundsPolicy.PayInPriorityOrder);
        Assert.False(small.Allocations[0].Applies);
        Assert.Equal(0, small.AllocatedAmount);

        var big = SplitCalculator.Plan(In(100_000_00), 100_000_00, [rule], InsufficientFundsPolicy.PayInPriorityOrder);
        Assert.True(big.Allocations[0].Allocated);
        Assert.Equal(10_000_00, big.AllocatedAmount);
    }

    [Fact]
    public void Sender_rules_match_the_account_name_loosely()
    {
        var rule = Percent(1_000) with { Condition = RuleCondition.FromSender, ConditionSenderName = "Acme Ltd" };

        Assert.True(SplitCalculator.Plan(In(1_000_00, "ACME NIGERIA LTD"), 1_000_00, [rule], InsufficientFundsPolicy.PayInPriorityOrder).Allocations[0].Allocated);
        Assert.False(SplitCalculator.Plan(In(1_000_00, "Zenith Corp"), 1_000_00, [rule], InsufficientFundsPolicy.PayInPriorityOrder).Allocations[0].Applies);
        Assert.False(SplitCalculator.Plan(In(1_000_00, null), 1_000_00, [rule], InsufficientFundsPolicy.PayInPriorityOrder).Allocations[0].Applies);
        Assert.True(SplitCalculator.SenderMatches("John Doe", "DOE, JOHN A."));
    }

    [Fact]
    public void Monthly_target_caps_the_rule_for_the_month()
    {
        // 50% of every inflow toward a ₦300,000 rent target. ₦250,000 already saved this month.
        var rule = Percent(5_000) with
        {
            ExecutionMode = RuleExecutionMode.MonthlyTarget, MonthlyTargetAmount = 300_000_00, AllocatedThisMonth = 250_000_00,
        };

        var plan = SplitCalculator.Plan(In(400_000_00), 400_000_00, [rule], InsufficientFundsPolicy.PayInPriorityOrder);
        Assert.Equal(50_000_00, plan.AllocatedAmount); // capped at what's left of the target, not 200,000

        var full = SplitCalculator.Plan(In(400_000_00), 400_000_00, [rule with { AllocatedThisMonth = 300_000_00 }], InsufficientFundsPolicy.PayInPriorityOrder);
        Assert.Equal(0, full.AllocatedAmount);
        Assert.False(full.Allocations[0].Applies);
    }

    [Fact]
    public void Preview_assumes_conditions_and_a_fresh_month()
    {
        var rules = new[]
        {
            Fixed(5_000) with { Condition = RuleCondition.FromSender, ConditionSenderName = "Employer" },
            Fixed(5_000) with { ExecutionMode = RuleExecutionMode.MonthlyTarget, MonthlyTargetAmount = 5_000_00, AllocatedThisMonth = 5_000_00 },
        };
        var plan = SplitCalculator.Plan(new InflowContext(100_000_00, null, IsPreview: true), 100_000_00, rules, InsufficientFundsPolicy.PayInPriorityOrder);
        Assert.Equal(10_000_00, plan.AllocatedAmount);
    }

    [Fact]
    public void Invariant_holds_for_random_inputs()
    {
        var rng = new Random(42);
        for (var i = 0; i < 2_000; i++)
        {
            var available = rng.NextInt64(0, 10_000_000_00);
            var baseAmount = rng.NextInt64(0, 10_000_000_00);
            var rules = Enumerable.Range(0, rng.Next(0, 8))
                .Select(_ => rng.Next(2) == 0 ? Fixed(rng.Next(1, 500_000), rng.Next(5)) : Percent(rng.Next(1, 3_000), rng.Next(5)))
                .Select(r => rng.Next(3) == 0 ? r with
                {
                    ExecutionMode = RuleExecutionMode.MonthlyTarget,
                    MonthlyTargetAmount = rng.NextInt64(1, 1_000_000_00),
                    AllocatedThisMonth = rng.NextInt64(0, 1_000_000_00),
                } : r)
                .Select(r => rng.Next(4) == 0 ? r with { Condition = RuleCondition.MinimumAmount, ConditionMinAmount = rng.NextInt64(1, 1_000_000_00) } : r)
                .ToList();
            var policy = rng.Next(2) == 0 ? InsufficientFundsPolicy.PayInPriorityOrder : InsufficientFundsPolicy.SkipCycle;

            var plan = SplitCalculator.Plan(In(baseAmount), available, rules, policy);

            Assert.Equal(available, plan.AllocatedAmount + plan.LeftoverAmount);
            Assert.True(plan.LeftoverAmount >= 0);
            Assert.Equal(plan.AllocatedAmount, plan.Allocations.Where(a => a.Allocated).Sum(a => a.Amount));
        }
    }
}
