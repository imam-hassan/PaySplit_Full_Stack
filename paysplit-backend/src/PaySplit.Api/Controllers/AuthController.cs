using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PaySplit.Api.Common;
using PaySplit.Api.Contracts;
using PaySplit.Api.Data;
using PaySplit.Api.Domain;
using PaySplit.Api.Integrations.Email;
using PaySplit.Api.Options;
using PaySplit.Api.Services;

namespace PaySplit.Api.Controllers;

[ApiController]
[AllowAnonymous]
[Route("api/auth")]
[EnableRateLimiting("auth")]
public class AuthController(
    UserManager<AppUser> users,
    AppDbContext db,
    TokenService tokens,
    LedgerService ledger,
    NotificationService notifications,
    IOptions<AppOptions> app,
    IOptions<JwtOptions> jwt,
    TimeProvider clock) : ControllerBase
{
    private const string GenericLoginError = "Email or password is incorrect.";

    [HttpPost("register")]
    public async Task<ActionResult<AuthResponse>> Register(RegisterRequest req, CancellationToken ct)
    {
        if (!req.AcceptedTerms)
            throw AppException.BadRequest("terms_required", "Please accept the Terms of Use and Privacy Policy, and confirm you're at least 18.");
        var email = req.Email.Trim().ToLowerInvariant();
        var user = new AppUser
        {
            Id = Guid.NewGuid(),
            UserName = email,
            Email = email,
            FirstName = req.FirstName.Trim(),
            LastName = req.LastName.Trim(),
            PhoneNumber = string.IsNullOrWhiteSpace(req.PhoneNumber) ? null : req.PhoneNumber.Trim(),
            CreatedAt = clock.UtcNow(),
        };

        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            var result = await users.CreateAsync(user, req.Password);
            if (!result.Succeeded)
            {
                // Don't reveal whether an email is registered beyond Identity's standard duplicate message.
                foreach (var e in result.Errors) ModelState.AddModelError(e.Code, e.Description);
                return ValidationProblem(ModelState);
            }

            ledger.CreateUserAccounts(user.Id);
            db.SplitSettings.Add(new SplitSettings { UserId = user.Id, UpdatedAt = clock.UtcNow() });
            await QueueConfirmationEmailAsync(user);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        if (app.Value.RequireConfirmedEmail)
            return Accepted(new { message = "Check your email to confirm your account, then sign in." });

        return Ok(await SignInAsync(user, ct));
    }

    [HttpPost("login")]
    public async Task<ActionResult<AuthResponse>> Login(LoginRequest req, CancellationToken ct) =>
        Ok(await SignInWithPasswordAsync(req, requireAdmin: false, ct));

    /// <summary>Admin sign-in (the Figma's admin login). Same checks, plus the user must have the Admin role.</summary>
    [HttpPost("admin/login")]
    public async Task<ActionResult<AuthResponse>> AdminLogin(LoginRequest req, CancellationToken ct) =>
        Ok(await SignInWithPasswordAsync(req, requireAdmin: true, ct));

    private async Task<AuthResponse> SignInWithPasswordAsync(LoginRequest req, bool requireAdmin, CancellationToken ct)
    {
        var user = await users.FindByEmailAsync(req.Email.Trim().ToLowerInvariant());
        if (user is null) throw new AppException(401, "invalid_credentials", GenericLoginError);

        if (await users.IsLockedOutAsync(user))
            throw new AppException(423, "account_locked", "Too many failed attempts. Try again in 15 minutes or reset your password.");

        if (!await users.CheckPasswordAsync(user, req.Password))
        {
            await users.AccessFailedAsync(user);
            throw new AppException(401, "invalid_credentials", GenericLoginError);
        }

        if (user.IsFrozen)
            throw new AppException(403, "account_frozen", "This account is frozen. Please contact support.");
        if (requireAdmin && !await users.IsInRoleAsync(user, Roles.Admin))
            throw new AppException(403, "not_admin", "This account doesn't have admin access.");
        if (app.Value.RequireConfirmedEmail && !user.EmailConfirmed)
            throw AppException.Forbidden("email_not_confirmed", "Please confirm your email first. We can resend the link.");

        await users.ResetAccessFailedCountAsync(user);
        user.LastLoginAt = clock.UtcNow();
        await users.UpdateAsync(user);
        return await SignInAsync(user, ct);
    }

    [HttpPost("refresh")]
    public async Task<ActionResult<AuthResponse>> Refresh(CancellationToken ct)
    {
        var raw = Request.Cookies[jwt.Value.RefreshCookieName];
        if (string.IsNullOrEmpty(raw))
            throw new AppException(401, "invalid_refresh_token", "Your session has expired. Please sign in again.");

        try
        {
            var (user, issued) = await tokens.RotateAsync(raw, Ip(), UserAgent(), ct);
            SetRefreshCookie(issued.RefreshToken, issued.RefreshTokenExpiresAt);
            return Ok(new AuthResponse(issued.AccessToken, issued.AccessTokenExpiresAt,
                user.ToDto(await HasAccountAsync(user.Id, ct), await tokens.RolesAsync(user.Id, ct))));
        }
        catch (AppException)
        {
            ClearRefreshCookie();
            throw;
        }
    }

    [HttpPost("logout")]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        var raw = Request.Cookies[jwt.Value.RefreshCookieName];
        if (!string.IsNullOrEmpty(raw)) await tokens.RevokeAsync(raw, ct);
        ClearRefreshCookie();
        return NoContent();
    }

    [HttpPost("confirm-email")]
    public async Task<IActionResult> ConfirmEmail(ConfirmEmailRequest req)
    {
        var user = await users.FindByIdAsync(req.UserId.ToString());
        if (user is null) throw AppException.BadRequest("invalid_token", "This link is invalid or has expired.");
        if (user.EmailConfirmed) return NoContent();

        var result = await users.ConfirmEmailAsync(user, Decode(req.Token));
        if (!result.Succeeded) throw AppException.BadRequest("invalid_token", "This link is invalid or has expired.");
        return NoContent();
    }

    [HttpPost("resend-confirmation")]
    public async Task<IActionResult> ResendConfirmation(ResendConfirmationRequest req, CancellationToken ct)
    {
        var user = await users.FindByEmailAsync(req.Email.Trim().ToLowerInvariant());
        if (user is not null && !user.EmailConfirmed)
        {
            await QueueConfirmationEmailAsync(user);
            await db.SaveChangesAsync(ct);
        }
        // Same answer either way, so this can't be used to find registered emails.
        return Accepted(new { message = "If that email needs confirming, we've sent a new link." });
    }

    [HttpPost("forgot-password")]
    public async Task<IActionResult> ForgotPassword(ForgotPasswordRequest req, CancellationToken ct)
    {
        var user = await users.FindByEmailAsync(req.Email.Trim().ToLowerInvariant());
        if (user is not null)
        {
            var token = Encode(await users.GeneratePasswordResetTokenAsync(user));
            var link = $"{app.Value.FrontendUrl.TrimEnd('/')}/reset-password?email={Uri.EscapeDataString(user.Email!)}&token={token}";
            notifications.QueueEmail(user.Email!, user.FullName, "Reset your PaySplit password",
                EmailTemplates.Wrap("Reset your password",
                    $"<p>Hi {EmailTemplates.Encode(user.FirstName)},</p><p>Someone asked to reset your PaySplit password. If it was you, use the button below. The link expires soon.</p><p>If it wasn't you, you can ignore this email.</p>",
                    "Reset password", link));
            await db.SaveChangesAsync(ct);
        }
        return Accepted(new { message = "If an account exists for that email, we've sent a reset link." });
    }

    [HttpPost("reset-password")]
    public async Task<IActionResult> ResetPassword(ResetPasswordRequest req, CancellationToken ct)
    {
        var user = await users.FindByEmailAsync(req.Email.Trim().ToLowerInvariant());
        if (user is null) throw AppException.BadRequest("invalid_token", "This link is invalid or has expired.");

        var result = await users.ResetPasswordAsync(user, Decode(req.Token), req.NewPassword);
        if (!result.Succeeded)
        {
            foreach (var e in result.Errors) ModelState.AddModelError(e.Code, e.Description);
            return ValidationProblem(ModelState);
        }

        await users.SetLockoutEndDateAsync(user, null);
        await tokens.RevokeAllAsync(user.Id, ct);
        await notifications.NotifyAsync(user.Id, NotificationType.Security, "Password changed",
            "Your password was reset and you were signed out everywhere. If this wasn't you, contact support.", ct: ct);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    // ---------- helpers ----------

    private async Task<AuthResponse> SignInAsync(AppUser user, CancellationToken ct)
    {
        var issued = await tokens.IssueAsync(user, Ip(), UserAgent(), ct: ct);
        SetRefreshCookie(issued.RefreshToken, issued.RefreshTokenExpiresAt);
        return new AuthResponse(issued.AccessToken, issued.AccessTokenExpiresAt,
            user.ToDto(await HasAccountAsync(user.Id, ct), await tokens.RolesAsync(user.Id, ct)));
    }

    private Task<bool> HasAccountAsync(Guid userId, CancellationToken ct) => db.CollectionAccounts.AnyAsync(a => a.UserId == userId, ct);

    private async Task QueueConfirmationEmailAsync(AppUser user)
    {
        var token = Encode(await users.GenerateEmailConfirmationTokenAsync(user));
        var link = $"{app.Value.FrontendUrl.TrimEnd('/')}/confirm-email?userId={user.Id}&token={token}";
        notifications.QueueEmail(user.Email!, user.FullName, "Confirm your PaySplit email",
            EmailTemplates.Wrap("Welcome to PaySplit",
                $"<p>Hi {EmailTemplates.Encode(user.FirstName)},</p><p>Please confirm your email address to finish setting up your account.</p>",
                "Confirm email", link));
    }

    private void SetRefreshCookie(string token, DateTime expiresAt) =>
        Response.Cookies.Append(jwt.Value.RefreshCookieName, token, new CookieOptions
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.None, // the React app may be on another domain
            Path = "/api/auth",
            Expires = expiresAt,
            IsEssential = true,
        });

    private void ClearRefreshCookie() =>
        Response.Cookies.Delete(jwt.Value.RefreshCookieName, new CookieOptions { Path = "/api/auth", Secure = true, SameSite = SameSiteMode.None });

    private string? Ip() => HttpContext.Connection.RemoteIpAddress?.ToString();
    private string? UserAgent() => Request.Headers.UserAgent.ToString();

    private static string Encode(string token) => WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));

    private static string Decode(string token)
    {
        try { return Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(token)); }
        catch (FormatException) { throw AppException.BadRequest("invalid_token", "This link is invalid or has expired."); }
    }
}

[ApiController]
[Authorize]
[Route("api/me")]
public class MeController(
    UserManager<AppUser> users,
    AppDbContext db,
    TokenService tokens,
    NotificationService notifications) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<UserDto>> Get(CancellationToken ct)
    {
        var user = await CurrentAsync();
        return user.ToDto(await db.CollectionAccounts.AnyAsync(a => a.UserId == user.Id, ct), await tokens.RolesAsync(user.Id, ct));
    }

    [HttpPut]
    public async Task<ActionResult<UserDto>> Update(UpdateProfileRequest req, CancellationToken ct)
    {
        var user = await CurrentAsync();
        user.FirstName = req.FirstName.Trim();
        user.LastName = req.LastName.Trim();
        user.PhoneNumber = string.IsNullOrWhiteSpace(req.PhoneNumber) ? null : req.PhoneNumber.Trim();
        var result = await users.UpdateAsync(user);
        if (!result.Succeeded) throw AppException.BadRequest("update_failed", "Could not update your profile.");
        return user.ToDto(await db.CollectionAccounts.AnyAsync(a => a.UserId == user.Id, ct), await tokens.RolesAsync(user.Id, ct));
    }

    [HttpPost("change-password")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest req, CancellationToken ct)
    {
        var user = await CurrentAsync();
        var result = await users.ChangePasswordAsync(user, req.CurrentPassword, req.NewPassword);
        if (!result.Succeeded)
        {
            foreach (var e in result.Errors) ModelState.AddModelError(e.Code, e.Description);
            return ValidationProblem(ModelState);
        }

        // New security stamp invalidates old access tokens; this kills refresh tokens too.
        await tokens.RevokeAllAsync(user.Id, ct);
        await notifications.NotifyAsync(user.Id, NotificationType.Security, "Password changed",
            "Your password was changed and other sessions were signed out. If this wasn't you, reset your password now.", ct: ct);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    private async Task<AppUser> CurrentAsync() =>
        await users.FindByIdAsync(User.GetUserId().ToString()) ?? throw new AppException(401, "unauthorized", "You are not signed in.");
}
