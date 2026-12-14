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
            PasswordChangedAt = string.IsNullOrEmpty(req.Password) ? null : clock.UtcNow(),
        };

        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            var result = string.IsNullOrEmpty(req.Password)
                ? await users.CreateAsync(user)              // password comes after the email code
                : await users.CreateAsync(user, req.Password);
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

        // Signed in straight away; the next screen asks for the 6-digit code we just emailed.
        return Ok(await SignInAsync(user, persistent: false, ct));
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
        return await SignInAsync(user, req.RememberMe, ct);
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
            SetRefreshCookie(issued);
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

    /// <summary>Confirm an email with the 6-digit code, without being signed in (e.g. from the login screen).</summary>
    [HttpPost("confirm-email")]
    public async Task<IActionResult> ConfirmEmail(ConfirmEmailRequest req)
    {
        var user = await users.FindByEmailAsync(req.Email.Trim().ToLowerInvariant());
        if (user is null) throw AppException.BadRequest("invalid_code", "That code is wrong or has expired. Ask for a new one.");
        if (user.EmailConfirmed) return NoContent();

        var result = await users.ConfirmEmailAsync(user, req.Code.Trim());
        if (!result.Succeeded) throw AppException.BadRequest("invalid_code", "That code is wrong or has expired. Ask for a new one.");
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
        return Accepted(new { message = "If that email needs confirming, we've sent a new code." });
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

        user.PasswordChangedAt = clock.UtcNow();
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

    private async Task<AuthResponse> SignInAsync(AppUser user, bool persistent, CancellationToken ct)
    {
        var issued = await tokens.IssueAsync(user, Ip(), UserAgent(), persistent, ct);
        SetRefreshCookie(issued);
        return new AuthResponse(issued.AccessToken, issued.AccessTokenExpiresAt,
            user.ToDto(await HasAccountAsync(user.Id, ct), await tokens.RolesAsync(user.Id, ct)));
    }

    private Task<bool> HasAccountAsync(Guid userId, CancellationToken ct) => db.CollectionAccounts.AnyAsync(a => a.UserId == userId, ct);

    private Task QueueConfirmationEmailAsync(AppUser user) => EmailCodes.QueueAsync(users, notifications, user);

    /// <summary>"Remember for 30 days" gets a cookie that survives closing the browser; otherwise it's a session cookie.</summary>
    private void SetRefreshCookie(IssuedTokens issued) =>
        Response.Cookies.Append(jwt.Value.RefreshCookieName, issued.RefreshToken, new CookieOptions
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.None, // the React app may be on another domain
            Path = "/api/auth",
            Expires = issued.Persistent ? new DateTimeOffset(issued.RefreshTokenExpiresAt) : null,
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
    NotificationService notifications,
    TimeProvider clock) : ControllerBase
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
        user.PasswordChangedAt = clock.UtcNow();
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

    /// <summary>
    /// First password, for accounts created without one (the Figma sign-up). Only after the email is
    /// confirmed, and only once: changing an existing password goes through change-password.
    /// </summary>
    [HttpPost("set-password")]
    [EnableRateLimiting("auth")]
    public async Task<ActionResult<UserDto>> SetPassword(SetPasswordRequest req, CancellationToken ct)
    {
        var user = await CurrentAsync();
        if (!user.EmailConfirmed)
            throw AppException.BadRequest("email_not_confirmed", "Confirm your email first.");
        if (await users.HasPasswordAsync(user))
            throw AppException.Conflict("password_already_set", "Your account already has a password. Use change password instead.");

        user.PasswordChangedAt = clock.UtcNow();
        var result = await users.AddPasswordAsync(user, req.NewPassword);
        if (!result.Succeeded)
        {
            foreach (var e in result.Errors) ModelState.AddModelError(e.Code, e.Description);
            return ValidationProblem(ModelState);
        }
        return user.ToDto(await db.CollectionAccounts.AnyAsync(a => a.UserId == user.Id, ct), await tokens.RolesAsync(user.Id, ct));
    }

    /// <summary>The signed-in user enters the 6-digit code from their email.</summary>
    [HttpPost("verify-email")]
    [EnableRateLimiting("auth")]
    public async Task<ActionResult<UserDto>> VerifyEmail(VerifyEmailCodeRequest req, CancellationToken ct)
    {
        var user = await CurrentAsync();
        if (!user.EmailConfirmed)
        {
            var result = await users.ConfirmEmailAsync(user, req.Code.Trim());
            if (!result.Succeeded) throw AppException.BadRequest("invalid_code", "That code is wrong or has expired. Ask for a new one.");
        }
        return user.ToDto(await db.CollectionAccounts.AnyAsync(a => a.UserId == user.Id, ct), await tokens.RolesAsync(user.Id, ct));
    }

    [HttpPost("resend-verification")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> ResendVerification(CancellationToken ct)
    {
        var user = await CurrentAsync();
        if (user.EmailConfirmed) return NoContent();
        await EmailCodes.QueueAsync(users, notifications, user);
        await db.SaveChangesAsync(ct);
        return Accepted();
    }

    // ---------- Profile photo ----------

    private const int MaxAvatarBytes = 512 * 1024;

    [HttpGet("avatar")]
    public async Task<IActionResult> GetAvatar(CancellationToken ct)
    {
        var avatar = await db.UserAvatars.AsNoTracking().SingleOrDefaultAsync(a => a.UserId == User.GetUserId(), ct);
        if (avatar is null) return NotFound();
        Response.Headers.CacheControl = "private, max-age=86400";
        return File(avatar.Data, avatar.ContentType);
    }

    [HttpPut("avatar")]
    [EnableRateLimiting("auth")]
    public async Task<ActionResult<UserDto>> UpdateAvatar(UpdateAvatarRequest req, CancellationToken ct)
    {
        var user = await CurrentAsync();
        var match = System.Text.RegularExpressions.Regex.Match(req.DataUrl, @"^data:(image/(?:jpeg|png|webp));base64,(.+)$");
        if (!match.Success)
            throw AppException.BadRequest("invalid_image", "Upload a JPG, PNG or WebP photo.");
        byte[] bytes;
        try { bytes = Convert.FromBase64String(match.Groups[2].Value); }
        catch (FormatException) { throw AppException.BadRequest("invalid_image", "That photo couldn't be read. Please try another."); }
        if (bytes.Length > MaxAvatarBytes)
            throw AppException.BadRequest("image_too_large", "Please use a photo under 512 KB.");
        var contentType = match.Groups[1].Value;
        if (!LooksLike(bytes, contentType))
            throw AppException.BadRequest("invalid_image", "That file isn't a valid photo.");

        var now = clock.UtcNow();
        var avatar = await db.UserAvatars.SingleOrDefaultAsync(a => a.UserId == user.Id, ct);
        if (avatar is null) db.UserAvatars.Add(avatar = new UserAvatar { UserId = user.Id });
        avatar.ContentType = contentType;
        avatar.Data = bytes;
        avatar.UpdatedAt = now;
        user.AvatarUpdatedAt = now;
        await db.SaveChangesAsync(ct);
        return user.ToDto(await db.CollectionAccounts.AnyAsync(a => a.UserId == user.Id, ct), await tokens.RolesAsync(user.Id, ct));
    }

    [HttpDelete("avatar")]
    public async Task<ActionResult<UserDto>> RemoveAvatar(CancellationToken ct)
    {
        var user = await CurrentAsync();
        await db.UserAvatars.Where(a => a.UserId == user.Id).ExecuteDeleteAsync(ct);
        user.AvatarUpdatedAt = null;
        await db.SaveChangesAsync(ct);
        return user.ToDto(await db.CollectionAccounts.AnyAsync(a => a.UserId == user.Id, ct), await tokens.RolesAsync(user.Id, ct));
    }

    /// <summary>Checks the file really starts like the image type it claims to be.</summary>
    private static bool LooksLike(byte[] b, string contentType) => contentType switch
    {
        "image/jpeg" => b.Length > 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF,
        "image/png" => b.Length > 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47,
        "image/webp" => b.Length > 12 && b[0] == 0x52 && b[1] == 0x49 && b[2] == 0x46 && b[3] == 0x46 && b[8] == 0x57 && b[9] == 0x45 && b[10] == 0x42 && b[11] == 0x50,
        _ => false,
    };

    // ---------- Notification preferences ----------

    [HttpGet("notification-preferences")]
    public async Task<NotificationPreferencesDto> GetPreferences()
    {
        var u = await CurrentAsync();
        return new NotificationPreferencesDto(u.EmailSalaryAlerts, u.EmailSplitAlerts, u.EmailAccountAlerts);
    }

    [HttpPut("notification-preferences")]
    public async Task<NotificationPreferencesDto> UpdatePreferences(NotificationPreferencesDto req, CancellationToken ct)
    {
        var u = await CurrentAsync();
        u.EmailSalaryAlerts = req.EmailSalaryAlerts;
        u.EmailSplitAlerts = req.EmailSplitAlerts;
        u.EmailAccountAlerts = req.EmailAccountAlerts;
        await db.SaveChangesAsync(ct);
        return new NotificationPreferencesDto(u.EmailSalaryAlerts, u.EmailSplitAlerts, u.EmailAccountAlerts);
    }

    private async Task<AppUser> CurrentAsync() =>
        await users.FindByIdAsync(User.GetUserId().ToString()) ?? throw new AppException(401, "unauthorized", "You are not signed in.");
}

/// <summary>Builds and queues the "Please check your email" message with the 6-digit code.</summary>
internal static class EmailCodes
{
    public static async Task QueueAsync(UserManager<AppUser> users, NotificationService notifications, AppUser user)
    {
        var code = await users.GenerateEmailConfirmationTokenAsync(user); // 6 digits, valid for a few minutes
        notifications.QueueEmail(user.Email!, user.FullName, $"{code} is your PaySplit code",
            EmailTemplates.Wrap("Confirm your email",
                $"<p>Hi {EmailTemplates.Encode(user.FirstName)},</p><p>Enter this code in PaySplit to confirm your email:</p>" +
                $"<p style=\"font-size:32px;font-weight:700;letter-spacing:8px;margin:16px 0\">{EmailTemplates.Encode(code)}</p>" +
                "<p>It expires in a few minutes. If you didn't sign up for PaySplit, you can ignore this email.</p>"));
    }
}
