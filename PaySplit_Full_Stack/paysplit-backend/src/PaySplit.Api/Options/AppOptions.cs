using System.ComponentModel.DataAnnotations;

namespace PaySplit.Api.Options;

public class AppOptions
{
    public const string Section = "App";
    /// <summary>Folder for the SQLite file and Data Protection keys. Mount a volume here in production.</summary>
    public string DataDirectory { get; set; } = "data";
    [Required] public string FrontendUrl { get; set; } = "http://localhost:5173";
    public string[] AllowedOrigins { get; set; } = [];
    public bool RequireConfirmedEmail { get; set; }
}

public class JwtOptions
{
    public const string Section = "Jwt";
    [Required] public string Issuer { get; set; } = "paysplit-api";
    [Required] public string Audience { get; set; } = "paysplit-web";
    /// <summary>At least 32 characters. Keep it in user-secrets / environment variables.</summary>
    [Required, MinLength(32)] public string SigningKey { get; set; } = "";
    public int AccessTokenMinutes { get; set; } = 15;
    /// <summary>Sign-in lifetime without "Remember for 30 days".</summary>
    public int RefreshTokenDays { get; set; } = 1;
    /// <summary>Sign-in lifetime with "Remember for 30 days".</summary>
    public int RememberMeDays { get; set; } = 30;
    public string RefreshCookieName { get; set; } = "ps_refresh";
}

public class SecurityOptions
{
    public const string Section = "Security";
    /// <summary>Secret for hashing BVN/NIN so duplicates can be found without storing them.</summary>
    [Required, MinLength(32)] public string PiiHashKey { get; set; } = "";
}

public class MonnifyOptions
{
    public const string Section = "Monnify";
    [Required] public string BaseUrl { get; set; } = "https://sandbox.monnify.com";
    [Required] public string ApiKey { get; set; } = "";
    [Required] public string SecretKey { get; set; } = "";
    [Required] public string ContractCode { get; set; } = "";
    /// <summary>Merchant wallet account number that funds disbursements.</summary>
    [Required] public string WalletAccountNumber { get; set; } = "";
    /// <summary>Monnify only signs webhooks in production. Turn this on when live.</summary>
    public bool RequireWebhookSignature { get; set; }
    /// <summary>Optional allow-list of webhook source IPs (Monnify publishes theirs).</summary>
    public string[] WebhookAllowedIps { get; set; } = [];
    public int TimeoutSeconds { get; set; } = 30;
}

public class DojahOptions
{
    public const string Section = "Dojah";
    [Required] public string BaseUrl { get; set; } = "https://sandbox.dojah.io";
    [Required] public string AppId { get; set; } = "";
    [Required] public string SecretKey { get; set; } = "";
    /// <summary>Minimum selfie-to-ID match confidence (0-100).</summary>
    public double SelfieMatchThreshold { get; set; } = 90;
    /// <summary>
    /// When false, KYC is a NIN lookup only (no selfie, no liveness). Turn it back on to require
    /// a live selfie that matches the ID photo.
    /// </summary>
    public bool RequireLiveness { get; set; } = true;
    public int TimeoutSeconds { get; set; } = 45;
}

public class EmailOptions
{
    public const string Section = "Email";
    /// <summary>"Log" writes emails to the console. "Smtp" sends them.</summary>
    public string Mode { get; set; } = "Log";
    public string FromEmail { get; set; } = "no-reply@paysplit.local";
    public string FromName { get; set; } = "PaySplit";
    public string SmtpHost { get; set; } = "";
    public int SmtpPort { get; set; } = 587;
    public string SmtpUser { get; set; } = "";
    public string SmtpPassword { get; set; } = "";
    public bool SmtpUseStartTls { get; set; } = true;
}

public class SplitOptions
{
    public const string Section = "Splits";
    /// <summary>How many times to retry a failed transfer before giving up and refunding.</summary>
    public int MaxTransferAttempts { get; set; } = 3;
    /// <summary>If a transfer's outcome is unknown for this long, flag it for a human.</summary>
    public int UnknownOutcomeReviewMinutes { get; set; } = 120;
    public int WorkerIntervalSeconds { get; set; } = 10;
    public int SchedulerIntervalSeconds { get; set; } = 60;
}
