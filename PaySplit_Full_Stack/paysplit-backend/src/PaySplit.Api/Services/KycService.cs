using Microsoft.EntityFrameworkCore;
using PaySplit.Api.Common;
using PaySplit.Api.Data;
using PaySplit.Api.Domain;
using PaySplit.Api.Integrations.Dojah;
using PaySplit.Api.Integrations.Monnify;

namespace PaySplit.Api.Services;

public record KycOutcome(KycStatus Status, string? Reason, CollectionAccount? Account, string? AccountError);

public class KycService(
    AppDbContext db,
    Microsoft.Extensions.Options.IOptions<PaySplit.Api.Options.DojahOptions> dojahOptions,
    IDojahClient dojah,
    PiiProtector pii,
    NotificationService notifications,
    CollectionAccountService collectionAccounts,
    TimeProvider clock,
    ILogger<KycService> logger)
{
    public const int MaxFailedAttemptsPerDay = 5;
    private const int MinImageBytes = 2 * 1024;
    private const int MaxImageBytes = 5 * 1024 * 1024;

    public bool LivenessRequired => dojahOptions.Value.RequireLiveness;

    public async Task<KycOutcome> VerifyAsync(Guid userId, KycIdType idType, string idNumber, string? selfie, CancellationToken ct)
    {
        var user = await db.Users.SingleAsync(u => u.Id == userId, ct);
        if (user.KycStatus == KycStatus.Verified)
            throw AppException.Conflict("kyc_already_verified", "Your identity is already verified.");

        idNumber = idNumber.Trim();
        if (idNumber.Length != 11 || !idNumber.All(char.IsAsciiDigit))
            throw AppException.BadRequest("invalid_id_number", $"{idType} must be exactly 11 digits.");

        if (!LivenessRequired && idType != KycIdType.NIN)
            throw AppException.BadRequest("nin_only", "For now, please verify with your NIN.");
        var image = LivenessRequired ? NormaliseImage(selfie ?? "") : null;

        var now = clock.UtcNow();
        var since = now.AddDays(-1);
        var recentFailures = await db.KycVerifications.CountAsync(k => k.UserId == userId && k.Status == KycStatus.Failed && k.CreatedAt > since, ct);
        if (recentFailures >= MaxFailedAttemptsPerDay)
            throw new AppException(429, "kyc_too_many_attempts", "Too many failed attempts. Please try again tomorrow.");

        var hash = pii.Hash(idNumber);
        var record = new KycVerification
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            IdType = idType,
            IdNumberMasked = Masking.Last4(idNumber),
            IdNumberHash = hash,
            ProviderName = "Dojah",
            CreatedAt = now,
        };

        var usedElsewhere = await db.KycVerifications.AnyAsync(k => k.IdNumberHash == hash && k.Status == KycStatus.Verified && k.UserId != userId, ct);
        if (usedElsewhere)
            return await FailAsync(user, record, "This ID is already linked to another PaySplit account.", ct);

        IdentityMatchResult match;
        if (image is null)
        {
            // NIN-only mode (liveness switched off): the NIN must exist on the national register.
            match = await dojah.LookupNinAsync(idNumber, ct);
            if (!match.Found)
                return await FailAsync(user, record, "We couldn't find that NIN. Please check the number.", ct);
        }
        else
        {
            // 1. Liveness: is a real person in front of the camera?
            var liveness = await dojah.CheckLivenessAsync(image, ct);
            record.LivenessPassed = liveness.Passed;
            record.LivenessScore = liveness.Probability;
            if (!liveness.Passed)
                return await FailAsync(user, record,
                    liveness.FaceDetected ? "We couldn't confirm a live selfie. Use good light, face the camera, and try again."
                                          : "We couldn't find a face in the photo. Please try again.", ct);

            // 2. Does the selfie match the photo held for this BVN/NIN?
            match = await dojah.VerifyIdWithSelfieAsync(idType, idNumber, image, ct);
            record.SelfieMatched = match.SelfieMatched;
            record.SelfieConfidence = match.Confidence;
            if (!match.Found)
                return await FailAsync(user, record, $"We couldn't find that {idType}. Please check the number.", ct);
            if (!match.SelfieMatched)
                return await FailAsync(user, record, $"Your selfie doesn't match the photo on your {idType}.", ct);
        }

        // Verified.
        record.Status = KycStatus.Verified;
        record.IdNumberProtected = pii.Protect(idNumber); // wiped once the collection account exists
        db.KycVerifications.Add(record);

        user.KycStatus = KycStatus.Verified;
        user.KycVerifiedAt = now;
        var legal = string.Join(' ', new[] { match.FirstName, match.MiddleName, match.LastName }.Where(s => !string.IsNullOrWhiteSpace(s)));
        user.LegalName = string.IsNullOrWhiteSpace(legal) ? user.FullName : ToTitle(legal);

        await notifications.NotifyAsync(userId, NotificationType.KycVerified, "Identity verified",
            "Your identity is verified. You can now receive your salary and send money with PaySplit.", "/dashboard", ct: ct);
        await db.SaveChangesAsync(ct);

        // 3. Open the collection account straight away. If Monnify is down, the user can retry from the app.
        try
        {
            var account = await collectionAccounts.EnsureAsync(userId, ct);
            return new KycOutcome(KycStatus.Verified, null, account, null);
        }
        catch (Exception ex) when (ex is ProviderException or AppException)
        {
            logger.LogWarning(ex, "Collection account creation failed after KYC for {UserId}", userId);
            return new KycOutcome(KycStatus.Verified, null, null,
                "Your identity is verified, but we couldn't open your collection account yet. Please try again shortly.");
        }
    }

    private async Task<KycOutcome> FailAsync(AppUser user, KycVerification record, string reason, CancellationToken ct)
    {
        record.Status = KycStatus.Failed;
        record.FailureReason = reason;
        db.KycVerifications.Add(record);
        if (user.KycStatus != KycStatus.Verified) user.KycStatus = KycStatus.Failed;
        await notifications.NotifyAsync(user.Id, NotificationType.KycFailed, "Identity check failed", reason, "/settings/verification", email: false, ct: ct);
        await db.SaveChangesAsync(ct);
        return new KycOutcome(KycStatus.Failed, reason, null, null);
    }

    /// <summary>Accepts raw base64 or a data URL; returns raw base64 after checking it's a sane image size.</summary>
    internal static string NormaliseImage(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
            throw AppException.BadRequest("selfie_required", "A selfie is required.");
        var comma = input.IndexOf(',');
        var b64 = input.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && comma > 0 ? input[(comma + 1)..] : input;
        b64 = b64.Trim();

        byte[] bytes;
        try { bytes = Convert.FromBase64String(b64); }
        catch (FormatException) { throw AppException.BadRequest("invalid_selfie", "The selfie image could not be read."); }

        if (bytes.Length < MinImageBytes || bytes.Length > MaxImageBytes)
            throw AppException.BadRequest("invalid_selfie", "The selfie must be a JPEG or PNG between 2 KB and 5 MB.");

        var isJpeg = bytes.Length > 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF;
        var isPng = bytes.Length > 8 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47;
        if (!isJpeg && !isPng)
            throw AppException.BadRequest("invalid_selfie", "The selfie must be a JPEG or PNG image.");

        return b64;
    }

    private static string ToTitle(string s) =>
        System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(s.Trim().ToLowerInvariant());
}

public class CollectionAccountService(
    AppDbContext db,
    IMonnifyClient monnify,
    PiiProtector pii,
    NotificationService notifications,
    TimeProvider clock,
    ILogger<CollectionAccountService> logger)
{
    public static string ReferenceFor(Guid userId) => $"PS-{userId:N}";

    /// <summary>Creates the user's Monnify reserved account if they don't have one. Safe to call repeatedly.</summary>
    public async Task<CollectionAccount> EnsureAsync(Guid userId, CancellationToken ct)
    {
        var existing = await db.CollectionAccounts.SingleOrDefaultAsync(a => a.UserId == userId, ct);
        if (existing is not null) return existing;

        var user = await db.Users.SingleAsync(u => u.Id == userId, ct);
        if (user.KycStatus != KycStatus.Verified)
            throw AppException.Forbidden("kyc_required", "Verify your identity first to get a collection account.");

        var reference = ReferenceFor(userId);

        // Monnify may already have it (e.g. a previous attempt timed out after Monnify created it).
        var reserved = await monnify.GetReservedAccountAsync(reference, ct);
        if (reserved is null)
        {
            var kyc = await db.KycVerifications
                .Where(k => k.UserId == userId && k.Status == KycStatus.Verified && k.IdNumberProtected != null)
                .OrderByDescending(k => k.CreatedAt)
                .FirstOrDefaultAsync(ct)
                ?? throw AppException.Conflict("kyc_data_missing", "Please verify your identity again to open your collection account.");

            var idNumber = pii.Unprotect(kyc.IdNumberProtected!);
            var name = user.LegalName ?? user.FullName;
            try
            {
                reserved = await monnify.CreateReservedAccountAsync(reference, name, user.Email!, name,
                    kyc.IdType == KycIdType.BVN ? idNumber : null,
                    kyc.IdType == KycIdType.NIN ? idNumber : null, ct);
            }
            catch (ProviderException ex) when (ex.OutcomeUnknown || ex.SafeMessage.Contains("exist", StringComparison.OrdinalIgnoreCase))
            {
                logger.LogInformation("Reserved account create was ambiguous for {UserId}; checking Monnify", userId);
                reserved = await monnify.GetReservedAccountAsync(reference, ct) ?? throw ex;
            }
        }

        var primary = reserved.Accounts.FirstOrDefault(a => !string.IsNullOrEmpty(a.AccountNumber))
                      ?? throw new ProviderException("Monnify", "No account number was returned.");

        var account = new CollectionAccount
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            AccountReference = reference,
            ReservationReference = reserved.ReservationReference,
            AccountNumber = primary.AccountNumber,
            AccountName = string.IsNullOrEmpty(primary.AccountName) ? reserved.AccountName : primary.AccountName,
            BankName = primary.BankName,
            BankCode = primary.BankCode,
            CreatedAt = clock.UtcNow(),
        };
        db.CollectionAccounts.Add(account);

        // We no longer need the raw ID number. Wipe every encrypted copy.
        var protectedCopies = await db.KycVerifications.Where(k => k.UserId == userId && k.IdNumberProtected != null).ToListAsync(ct);
        foreach (var k in protectedCopies) k.IdNumberProtected = null;

        await notifications.NotifyAsync(userId, NotificationType.CollectionAccountCreated, "Your collection account is ready",
            $"Give your employer this account for your salary: {account.AccountNumber} ({account.BankName}).", "/dashboard", ct: ct);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Another request created it at the same moment.
            db.ChangeTracker.Clear();
            return await db.CollectionAccounts.SingleAsync(a => a.UserId == userId, ct);
        }
        return account;
    }
}
