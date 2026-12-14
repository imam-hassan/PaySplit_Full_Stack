namespace PaySplit.Api.Domain;

/// <summary>
/// One account in the double-entry ledger. All money is in kobo (long).
/// Balance is a cached sum of its entries; it can always be rebuilt from LedgerEntries.
/// </summary>
public class LedgerAccount
{
    public Guid Id { get; set; }
    public Guid? UserId { get; set; }
    public LedgerAccountType Type { get; set; }
    public string Name { get; set; } = "";
    public string Currency { get; set; } = "NGN";
    public long Balance { get; set; }
    /// <summary>Only system accounts may go negative.</summary>
    public bool AllowNegative { get; set; }
    /// <summary>Optimistic concurrency token. Bumped on every balance change.</summary>
    public long Version { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>
/// A set of entries that always sums to zero, so money is never created or lost.
/// Reference is unique: posting the same business event twice is impossible.
/// </summary>
public class LedgerTransaction
{
    public Guid Id { get; set; }
    /// <summary>Internal idempotency key, e.g. "transfer-hold:{id}". Unique.</summary>
    public string Reference { get; set; } = "";
    /// <summary>Short reference for people, e.g. "PS-20261210-7KQ2M9". Shown in the app and on receipts.</summary>
    public string DisplayReference { get; set; } = "";
    public LedgerTransactionType Type { get; set; }
    public Guid? UserId { get; set; }
    public string Description { get; set; } = "";
    public long Amount { get; set; }
    public DateTime CreatedAt { get; set; }

    public Guid? PayInId { get; set; }
    public Guid? SplitRunId { get; set; }
    public Guid? TransferId { get; set; }
    public Guid? SavingsWalletId { get; set; }

    public List<LedgerEntry> Entries { get; set; } = new();
}

public class LedgerEntry
{
    public Guid Id { get; set; }
    public Guid TransactionId { get; set; }
    public Guid AccountId { get; set; }
    /// <summary>Signed amount in kobo. Positive adds to the account, negative takes from it.</summary>
    public long Amount { get; set; }
    /// <summary>The account balance right after this entry. Makes statements easy and audits obvious.</summary>
    public long BalanceAfter { get; set; }
    public DateTime CreatedAt { get; set; }

    public LedgerTransaction? Transaction { get; set; }
    public LedgerAccount? Account { get; set; }
}

public static class SystemAccounts
{
    public static readonly Guid ExternalInflowId = new("00000000-0000-0000-0000-00000000a001");
    public static readonly Guid ExternalPayoutsId = new("00000000-0000-0000-0000-00000000a002");
}
