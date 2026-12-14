namespace PaySplit.Api.Domain;

public class SplitSettings
{
    public Guid UserId { get; set; }
    /// <summary>When off, pay-ins wait until the user presses "Run split".</summary>
    public bool AutoRun { get; set; } = true;
    public SplitTriggerMode TriggerMode { get; set; } = SplitTriggerMode.OnPayIn;
    /// <summary>Day of month (1-28) pay-ins are split when TriggerMode is OnPayDay. Also shown as the expected pay date.</summary>
    public int PayDay { get; set; } = 25;
    public InsufficientFundsPolicy InsufficientFundsPolicy { get; set; } = InsufficientFundsPolicy.PayInPriorityOrder;
    /// <summary>"Monthly salary baseline": used for previews and planning before (or alongside) real pay-ins.</summary>
    public long? ExpectedIncome { get; set; }
    /// <summary>Who pays the salary, from the setup wizard's "Employer" field.</summary>
    public string? EmployerName { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public class SplitRule
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public string Name { get; set; } = "";
    public RuleDestinationType DestinationType { get; set; }
    public Guid? BeneficiaryId { get; set; }
    public Guid? SavingsWalletId { get; set; }
    public RuleAmountType AmountType { get; set; }
    /// <summary>Kobo, for Fixed rules.</summary>
    public long? FixedAmount { get; set; }
    /// <summary>Basis points (1% = 100), for Percentage rules.</summary>
    public int? PercentageBasisPoints { get; set; }

    public RuleCondition Condition { get; set; } = RuleCondition.EveryInflow;
    /// <summary>Kobo, for MinimumAmount.</summary>
    public long? ConditionMinAmount { get; set; }
    /// <summary>For FromSender: must match the sender's bank account name.</summary>
    public string? ConditionSenderName { get; set; }

    public RuleExecutionMode ExecutionMode { get; set; } = RuleExecutionMode.AsMoneyComesIn;
    /// <summary>Kobo, for MonthlyTarget: the most this rule moves in one calendar month.</summary>
    public long? MonthlyTargetAmount { get; set; }

    /// <summary>Lower runs first.</summary>
    public int Priority { get; set; }
    /// <summary>False = paused.</summary>
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public Beneficiary? Beneficiary { get; set; }
    public SavingsWallet? SavingsWallet { get; set; }
}

/// <summary>Money received into a user's collection account.</summary>
public class PayIn
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    /// <summary>Monnify transactionReference. Unique, so one payment is credited once.</summary>
    public string ProviderReference { get; set; } = "";
    public string? PaymentReference { get; set; }
    public long Amount { get; set; }
    /// <summary>Fee the provider kept (absorbed by the platform, shown for reconciliation).</summary>
    public long ProviderFee { get; set; }
    public string? SenderName { get; set; }
    public string? SenderBank { get; set; }
    /// <summary>Calendar month (Nigerian time) it was received in, e.g. "2026-12".</summary>
    public string CycleKey { get; set; } = "";
    public DateTime PaidAt { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>
/// One split. RunKey is unique per user:
///   "payin:{payInId}"  - a pay-in can only ever be split once,
///   "manual:{key}"     - a manual "split my balance" run, keyed by the client's Idempotency-Key.
/// The database enforces it, so webhook + scheduler + button can never double-run.
/// </summary>
public class SplitRun
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public string RunKey { get; set; } = "";
    public SplitRunSource Source { get; set; }
    public Guid? PayInId { get; set; }
    /// <summary>Calendar month the run happened in. Monthly targets are counted per CycleKey.</summary>
    public string CycleKey { get; set; } = "";
    public SplitTrigger Trigger { get; set; }
    public SplitRunStatus Status { get; set; }
    /// <summary>The inflow amount rules were applied to.</summary>
    public long BaseAmount { get; set; }
    public string? SenderName { get; set; }
    /// <summary>Money the run was allowed to use.</summary>
    public long AvailableAmount { get; set; }
    public long AllocatedAmount { get; set; }
    /// <summary>Stays in the collection account (unallocated plus rounding).</summary>
    public long LeftoverAmount { get; set; }
    public string? Note { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? CompletedAt { get; set; }

    public List<SplitAllocation> Allocations { get; set; } = new();
}

public class SplitAllocation
{
    public Guid Id { get; set; }
    public Guid SplitRunId { get; set; }
    public Guid? RuleId { get; set; }
    // Snapshot of the rule at run time, so history never changes when rules change.
    public string RuleName { get; set; } = "";
    public RuleAmountType AmountType { get; set; }
    public long? FixedAmount { get; set; }
    public int? PercentageBasisPoints { get; set; }
    public RuleExecutionMode ExecutionMode { get; set; }
    public RuleDestinationType DestinationType { get; set; }
    public Guid? BeneficiaryId { get; set; }
    public Guid? SavingsWalletId { get; set; }
    public string DestinationLabel { get; set; } = "";
    public int Priority { get; set; }
    public long Amount { get; set; }
    public AllocationStatus Status { get; set; }
    public string? Note { get; set; }
    public Guid? TransferId { get; set; }

    public SplitRun? SplitRun { get; set; }
}
