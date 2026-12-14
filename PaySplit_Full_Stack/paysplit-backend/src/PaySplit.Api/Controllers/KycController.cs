using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using PaySplit.Api.Common;
using PaySplit.Api.Contracts;
using PaySplit.Api.Data;
using PaySplit.Api.Domain;
using PaySplit.Api.Integrations.Monnify;
using PaySplit.Api.Services;

namespace PaySplit.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/kyc")]
public class KycController(AppDbContext db, KycService kyc, TimeProvider clock) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<KycStatusDto>> Status(CancellationToken ct)
    {
        var userId = User.GetUserId();
        var user = await db.Users.AsNoTracking().SingleAsync(u => u.Id == userId, ct);
        var latest = await db.KycVerifications.AsNoTracking()
            .Where(k => k.UserId == userId)
            .OrderByDescending(k => k.CreatedAt)
            .FirstOrDefaultAsync(ct);
        var verified = await db.KycVerifications.AsNoTracking()
            .Where(k => k.UserId == userId && k.Status == KycStatus.Verified)
            .OrderByDescending(k => k.CreatedAt)
            .FirstOrDefaultAsync(ct);
        var since = clock.UtcNow().AddDays(-1);
        var failures = await db.KycVerifications.CountAsync(k => k.UserId == userId && k.Status == KycStatus.Failed && k.CreatedAt > since, ct);

        var shown = verified ?? latest;
        return new KycStatusDto(user.KycStatus, shown?.IdType, shown?.IdNumberMasked, user.KycVerifiedAt,
            latest?.Status == KycStatus.Failed ? latest.FailureReason : null,
            Math.Max(0, KycService.MaxFailedAttemptsPerDay - failures), kyc.LivenessRequired);
    }

    /// <summary>
    /// With liveness on: BVN or NIN + a live selfie (liveness check, then selfie-to-ID match).
    /// With Dojah:RequireLiveness = false: NIN only, checked against the national register.
    /// </summary>
    [HttpPost("verify")]
    [EnableRateLimiting("kyc")]
    [RequestSizeLimit(8 * 1024 * 1024)]
    public async Task<ActionResult<KycVerifyResponse>> Verify(KycVerifyRequest req, CancellationToken ct)
    {
        var outcome = await kyc.VerifyAsync(User.GetUserId(), req.IdType, req.IdNumber, req.SelfieImage, ct);
        return new KycVerifyResponse(outcome.Status, outcome.Reason, outcome.Account?.ToDto(), outcome.AccountError);
    }
}

[ApiController]
[Authorize]
[Route("api/collection-account")]
public class CollectionAccountController(AppDbContext db, CollectionAccountService accounts) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<CollectionAccountDto>> Get(CancellationToken ct)
    {
        var userId = User.GetUserId();
        var account = await db.CollectionAccounts.AsNoTracking().SingleOrDefaultAsync(a => a.UserId == userId, ct);
        if (account is null) return NotFound();
        return account.ToDto();
    }

    /// <summary>
    /// "Check for new payments": asks Monnify for recent pay-ins on this account and credits any we missed.
    /// Each one is still verified and credited once only. Handy locally, where webhooks can't reach you.
    /// </summary>
    [HttpPost("sync")]
    [EnableRateLimiting("lookup")]
    public async Task<IActionResult> Sync([FromServices] IMonnifyClient monnify, [FromServices] PayInService payIns, CancellationToken ct)
    {
        var userId = User.GetUserId();
        var account = await db.CollectionAccounts.AsNoTracking().SingleOrDefaultAsync(a => a.UserId == userId, ct)
                      ?? throw AppException.NotFound("Collection account");
        var refs = await monnify.GetReservedAccountTransactionRefsAsync(account.AccountReference, ct);
        var known = await db.PayIns.Where(p => refs.Contains(p.ProviderReference)).Select(p => p.ProviderReference).ToListAsync(ct);
        var missing = refs.Except(known).ToList();
        foreach (var r in missing)
            await payIns.HandleCollectionAsync(r, null, null, ct);
        return Ok(new { checkedCount = refs.Count, newPayIns = missing.Count });
    }

    /// <summary>Creates the account if it doesn't exist yet (e.g. Monnify was down at KYC time). Safe to call again.</summary>
    [HttpPost]
    [EnableRateLimiting("kyc")]
    public async Task<ActionResult<CollectionAccountDto>> Create(CancellationToken ct)
    {
        var account = await accounts.EnsureAsync(User.GetUserId(), ct);
        return account.ToDto();
    }
}
