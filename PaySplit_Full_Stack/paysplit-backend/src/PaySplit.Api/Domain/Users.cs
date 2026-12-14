using Microsoft.AspNetCore.Identity;

namespace PaySplit.Api.Domain;

public class AppUser : IdentityUser<Guid>
{
    public string FirstName { get; set; } = "";
    public string LastName { get; set; } = "";
    public DateTime CreatedAt { get; set; }

    public KycStatus KycStatus { get; set; } = KycStatus.NotStarted;
    public DateTime? KycVerifiedAt { get; set; }

    /// <summary>Legal name as returned by the KYC provider. Used for the collection account.</summary>
    public string? LegalName { get; set; }

    /// <summary>Frozen accounts can't sign in and no money moves for them. Set by an admin.</summary>
    public bool IsFrozen { get; set; }
    public string? FrozenReason { get; set; }
    public DateTime? FrozenAt { get; set; }
    public DateTime? LastLoginAt { get; set; }

    /// <summary>Shown on the profile page as "Password last updated".</summary>
    public DateTime? PasswordChangedAt { get; set; }
    /// <summary>When the profile photo last changed (the photo itself is in UserAvatars). Null = no photo.</summary>
    public DateTime? AvatarUpdatedAt { get; set; }

    // Email notification choices from the profile page. Security emails are always sent.
    public bool EmailSalaryAlerts { get; set; } = true;
    public bool EmailSplitAlerts { get; set; } = true;
    public bool EmailAccountAlerts { get; set; } = true;

    public string FullName => $"{FirstName} {LastName}".Trim();
}

/// <summary>
/// Profile photo, kept out of the users table so the photo isn't loaded on every request
/// (the user row is read to check each sign-in token).
/// </summary>
public class UserAvatar
{
    public Guid UserId { get; set; }
    public string ContentType { get; set; } = "";
    public byte[] Data { get; set; } = [];
    public DateTime UpdatedAt { get; set; }
}

public class RefreshToken
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    /// <summary>SHA-256 of the token. The raw token is never stored.</summary>
    public string TokenHash { get; set; } = "";
    /// <summary>All tokens from one sign-in share a family, so reuse can revoke the whole chain.</summary>
    public Guid FamilyId { get; set; }
    /// <summary>"Remember for 30 days" was ticked. Otherwise the session ends with the browser (or after a day).</summary>
    public bool Persistent { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? RevokedAt { get; set; }
    public Guid? ReplacedById { get; set; }
    public string? CreatedByIp { get; set; }
    public string? UserAgent { get; set; }

    public bool IsActive(DateTime now) => RevokedAt is null && ExpiresAt > now;
}

public class KycVerification
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public KycIdType IdType { get; set; }
    /// <summary>Last 4 digits only, for display.</summary>
    public string IdNumberMasked { get; set; } = "";
    /// <summary>Keyed HMAC of the ID number. Lets us block one BVN/NIN on many accounts without storing it.</summary>
    public string IdNumberHash { get; set; } = "";
    /// <summary>Encrypted ID number, kept only until the collection account is created, then wiped.</summary>
    public string? IdNumberProtected { get; set; }
    public KycStatus Status { get; set; }
    public bool LivenessPassed { get; set; }
    public double? LivenessScore { get; set; }
    public bool SelfieMatched { get; set; }
    public double? SelfieConfidence { get; set; }
    public string? FailureReason { get; set; }
    public string? ProviderName { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class CollectionAccount
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    /// <summary>Our reference on Monnify (unique per user).</summary>
    public string AccountReference { get; set; } = "";
    public string? ReservationReference { get; set; }
    public string AccountNumber { get; set; } = "";
    public string AccountName { get; set; } = "";
    public string BankName { get; set; } = "";
    public string BankCode { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}

/// <summary>Every admin action is recorded here.</summary>
public class AdminAuditLog
{
    public Guid Id { get; set; }
    public Guid AdminUserId { get; set; }
    public string AdminEmail { get; set; } = "";
    public string Action { get; set; } = "";
    public string TargetType { get; set; } = "";
    public Guid? TargetId { get; set; }
    public string? Details { get; set; }
    public DateTime CreatedAt { get; set; }
}

public static class Roles
{
    public const string Admin = "Admin";
}
