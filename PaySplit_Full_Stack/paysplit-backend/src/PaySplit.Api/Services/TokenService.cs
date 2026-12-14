using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using PaySplit.Api.Common;
using PaySplit.Api.Data;
using PaySplit.Api.Domain;
using PaySplit.Api.Options;

namespace PaySplit.Api.Services;

public record IssuedTokens(string AccessToken, DateTime AccessTokenExpiresAt, string RefreshToken, DateTime RefreshTokenExpiresAt, bool Persistent);

/// <summary>
/// Short-lived JWT access tokens + long-lived refresh tokens.
/// Refresh tokens are random, stored only as SHA-256 hashes, rotated on every use,
/// and if an old one is ever reused the whole sign-in family is revoked (stolen-token defence).
/// </summary>
public class TokenService(AppDbContext db, IOptions<JwtOptions> jwtOptions, TimeProvider clock)
{
    private readonly JwtOptions _jwt = jwtOptions.Value;

    public static SymmetricSecurityKey SigningKey(JwtOptions o) => new(Encoding.UTF8.GetBytes(o.SigningKey));

    public async Task<IssuedTokens> IssueAsync(AppUser user, string? ip, string? userAgent, bool persistent = false, CancellationToken ct = default)
    {
        var (access, accessExp) = CreateAccessToken(user, await RolesAsync(user.Id, ct));
        var (raw, entity) = NewRefreshToken(user.Id, Guid.NewGuid(), persistent, ip, userAgent);
        db.RefreshTokens.Add(entity);
        await db.SaveChangesAsync(ct);
        return new IssuedTokens(access, accessExp, raw, entity.ExpiresAt, persistent);
    }

    public async Task<(AppUser User, IssuedTokens Tokens)> RotateAsync(string rawRefreshToken, string? ip, string? userAgent, CancellationToken ct)
    {
        var now = clock.UtcNow();
        var hash = HashToken(rawRefreshToken);
        var existing = await db.RefreshTokens.SingleOrDefaultAsync(t => t.TokenHash == hash, ct)
                       ?? throw Unauthorized();

        if (existing.RevokedAt is not null)
        {
            // A rotated token was used again: someone else may have it. Kill the whole family.
            await RevokeFamilyAsync(existing.UserId, existing.FamilyId, ct);
            throw Unauthorized();
        }
        if (existing.ExpiresAt <= now) throw Unauthorized();

        var user = await db.Users.SingleOrDefaultAsync(u => u.Id == existing.UserId, ct) ?? throw Unauthorized();
        if (user.LockoutEnd is not null && user.LockoutEnd > DateTimeOffset.UtcNow) throw Unauthorized();
        if (user.IsFrozen)
            throw new AppException(403, "account_frozen", "This account is frozen. Please contact support.");

        var (access, accessExp) = CreateAccessToken(user, await RolesAsync(user.Id, ct));
        var (raw, next) = NewRefreshToken(user.Id, existing.FamilyId, existing.Persistent, ip, userAgent);
        existing.RevokedAt = now;
        existing.ReplacedById = next.Id;
        db.RefreshTokens.Add(next);
        await db.SaveChangesAsync(ct);

        return (user, new IssuedTokens(access, accessExp, raw, next.ExpiresAt, next.Persistent));
    }

    public async Task RevokeAsync(string rawRefreshToken, CancellationToken ct)
    {
        var hash = HashToken(rawRefreshToken);
        var token = await db.RefreshTokens.SingleOrDefaultAsync(t => t.TokenHash == hash, ct);
        if (token is null || token.RevokedAt is not null) return;
        token.RevokedAt = clock.UtcNow();
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Signs the user out everywhere (used after a password change/reset).</summary>
    public async Task RevokeAllAsync(Guid userId, CancellationToken ct)
    {
        var now = clock.UtcNow();
        var active = await db.RefreshTokens.Where(t => t.UserId == userId && t.RevokedAt == null).ToListAsync(ct);
        foreach (var t in active) t.RevokedAt = now;
        await db.SaveChangesAsync(ct);
    }

    private async Task RevokeFamilyAsync(Guid userId, Guid familyId, CancellationToken ct)
    {
        var now = clock.UtcNow();
        var family = await db.RefreshTokens.Where(t => t.UserId == userId && t.FamilyId == familyId && t.RevokedAt == null).ToListAsync(ct);
        foreach (var t in family) t.RevokedAt = now;
        await db.SaveChangesAsync(ct);
    }

    public async Task<List<string>> RolesAsync(Guid userId, CancellationToken ct) =>
        await (from ur in db.UserRoles
               join r in db.Roles on ur.RoleId equals r.Id
               where ur.UserId == userId
               select r.Name!).ToListAsync(ct);

    private (string Token, DateTime ExpiresAt) CreateAccessToken(AppUser user, IReadOnlyList<string> roles)
    {
        var now = clock.UtcNow();
        var expires = now.AddMinutes(_jwt.AccessTokenMinutes);
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new(JwtRegisteredClaimNames.Email, user.Email ?? ""),
            new(JwtRegisteredClaimNames.GivenName, user.FirstName),
            new(JwtRegisteredClaimNames.FamilyName, user.LastName),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
            // Lets us invalidate access tokens after a password change.
            new("sstamp", user.SecurityStamp ?? ""),
        };
        claims.AddRange(roles.Select(r => new Claim("role", r)));

        var descriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(claims),
            IssuedAt = now,
            NotBefore = now,
            Expires = expires,
            Issuer = _jwt.Issuer,
            Audience = _jwt.Audience,
            SigningCredentials = new SigningCredentials(SigningKey(_jwt), SecurityAlgorithms.HmacSha256),
        };
        return (new JsonWebTokenHandler().CreateToken(descriptor), expires);
    }

    private (string Raw, RefreshToken Entity) NewRefreshToken(Guid userId, Guid familyId, bool persistent, string? ip, string? userAgent)
    {
        var raw = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(64));
        var now = clock.UtcNow();
        return (raw, new RefreshToken
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            FamilyId = familyId,
            Persistent = persistent,
            TokenHash = HashToken(raw),
            CreatedAt = now,
            ExpiresAt = now.AddDays(persistent ? _jwt.RememberMeDays : _jwt.RefreshTokenDays),
            CreatedByIp = ip,
            UserAgent = userAgent is { Length: > 200 } ? userAgent[..200] : userAgent,
        });
    }

    private static string HashToken(string raw) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));

    private static AppException Unauthorized() => new(401, "invalid_refresh_token", "Your session has expired. Please sign in again.");
}
