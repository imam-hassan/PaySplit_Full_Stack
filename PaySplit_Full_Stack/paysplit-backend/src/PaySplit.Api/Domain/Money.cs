namespace PaySplit.Api.Domain;

public class SavingsWallet
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public string Name { get; set; } = "";
    /// <summary>One of WalletOptions.Categories, e.g. "Emergency", "Vacation".</summary>
    public string Category { get; set; } = "Savings";
    /// <summary>One of WalletOptions.Colors, e.g. "Green".</summary>
    public string AccentColor { get; set; } = "Blue";
    /// <summary>Null means "No targeted amount".</summary>
    public long? TargetAmount { get; set; }
    public Guid LedgerAccountId { get; set; }
    public bool IsArchived { get; set; }
    public DateTime CreatedAt { get; set; }

    public LedgerAccount? LedgerAccount { get; set; }
}

public class Beneficiary
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    /// <summary>What the user calls them, e.g. "Mum".</summary>
    public string Nickname { get; set; } = "";
    /// <summary>Name returned by the bank (name enquiry). Never taken from the client.</summary>
    public string AccountName { get; set; } = "";
    public string AccountNumber { get; set; } = "";
    public string BankCode { get; set; } = "";
    public string BankName { get; set; } = "";
    /// <summary>Same list as wallet categories (Rent, Family, ...). For grouping and reports.</summary>
    public string Category { get; set; } = "Other";
    /// <summary>Optional note sent with every transfer to this beneficiary, e.g. "Payment for rent".</summary>
    public string? Narration { get; set; }
    public bool IsDeleted { get; set; }
    public DateTime CreatedAt { get; set; }
}

public static class WalletOptions
{
    public static readonly string[] Categories =
        ["Savings", "Emergency", "Vacation", "Investment", "Rent", "Education", "Bills", "Business", "Family", "Other"];

    public static readonly string[] Colors =
        ["Green", "Orange", "Purple", "Blue", "Red", "Yellow", "Teal", "Pink", "Gray"];
}
