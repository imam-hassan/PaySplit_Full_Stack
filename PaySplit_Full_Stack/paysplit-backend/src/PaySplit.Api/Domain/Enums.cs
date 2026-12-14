namespace PaySplit.Api.Domain;

public enum KycStatus { NotStarted, Verified, Failed }

public enum KycIdType { BVN, NIN }

public enum LedgerAccountType
{
    /// <summary>User's available money (mirrors the Monnify collection account).</summary>
    Collection,
    /// <summary>User money reserved for transfers that are on their way out.</summary>
    InTransit,
    /// <summary>A user's savings wallet.</summary>
    Savings,
    /// <summary>System: source of all money paid in from outside. Goes negative.</summary>
    ExternalInflow,
    /// <summary>System: sink for all money paid out to outside banks.</summary>
    ExternalPayouts,
}

public enum LedgerTransactionType
{
    PayIn,
    SavingsAllocation,
    SavingsWithdrawal,
    TransferHold,
    TransferSettled,
    TransferRefund,
    TransferReversal,
}

public enum RuleAmountType { Fixed, Percentage }

public enum RuleDestinationType { Beneficiary, Savings }

/// <summary>Which incoming payments a rule applies to.</summary>
public enum RuleCondition
{
    /// <summary>Every eligible inflow.</summary>
    EveryInflow,
    /// <summary>Only inflows at or above ConditionMinAmount.</summary>
    MinimumAmount,
    /// <summary>Only inflows whose sender account name matches ConditionSenderName.</summary>
    FromSender,
}

/// <summary>How often a rule allocates.</summary>
public enum RuleExecutionMode
{
    /// <summary>Allocate on every qualifying inflow.</summary>
    AsMoneyComesIn,
    /// <summary>Allocate on qualifying inflows until MonthlyTargetAmount is reached for the month.</summary>
    MonthlyTarget,
}

public enum SplitTriggerMode
{
    /// <summary>Each pay-in is split as soon as it lands in the collection account.</summary>
    OnPayIn,
    /// <summary>Pay-ins wait in the collection account and are split on the user's pay day.</summary>
    OnPayDay,
}

public enum InsufficientFundsPolicy
{
    /// <summary>Pay rules in priority order and skip any rule that no longer fits.</summary>
    PayInPriorityOrder,
    /// <summary>If the money can't cover every rule, skip the whole cycle and tell the user.</summary>
    SkipCycle,
}

public enum SplitTrigger { PayIn, Schedule, Manual }

/// <summary>What a split run was funded by.</summary>
public enum SplitRunSource
{
    /// <summary>One specific pay-in (the normal case). Each pay-in can be split once only.</summary>
    PayIn,
    /// <summary>The user chose to split money already sitting in the collection account.</summary>
    AvailableBalance,
}

public enum SplitRunStatus
{
    /// <summary>Allocations made, some transfers still in flight.</summary>
    Processing,
    Completed,
    CompletedWithFailures,
    /// <summary>Nothing was moved (no matching rules, no money, or SkipCycle policy).</summary>
    Skipped,
}

public enum AllocationStatus { Pending, Processing, Succeeded, Failed, Skipped }

public enum TransferStatus
{
    /// <summary>Waiting to be sent to the provider (first send or a retry).</summary>
    Pending,
    /// <summary>Being sent right now (claimed by a worker).</summary>
    Submitting,
    /// <summary>Provider accepted it; final result not known yet.</summary>
    Processing,
    /// <summary>Provider needs OTP authorisation on the merchant account.</summary>
    AwaitingAuthorization,
    Succeeded,
    Failed,
    /// <summary>Was successful, then the bank sent the money back.</summary>
    Reversed,
    /// <summary>Outcome unknown for too long. A human must check before anything else happens.</summary>
    NeedsReview,
}

public enum NotificationType
{
    KycVerified,
    KycFailed,
    CollectionAccountCreated,
    PayInReceived,
    SplitCompleted,
    SplitCompletedWithFailures,
    SplitSkipped,
    TransferSucceeded,
    TransferFailed,
    TransferReversed,
    SavingsWithdrawal,
    Security,
    AccountFrozen,
    AccountUnfrozen,
}

public enum OutboxStatus { Pending, Sent, Failed }
