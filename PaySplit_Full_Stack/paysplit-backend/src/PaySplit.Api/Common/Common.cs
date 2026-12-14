using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace PaySplit.Api.Common;

/// <summary>An expected error that becomes a clean ProblemDetails response.</summary>
public class AppException(int status, string code, string message) : Exception(message)
{
    public int Status { get; } = status;
    public string Code { get; } = code;

    public static AppException NotFound(string what) => new(404, "not_found", $"{what} was not found.");
    public static AppException BadRequest(string code, string message) => new(400, code, message);
    public static AppException Conflict(string code, string message) => new(409, code, message);
    public static AppException Forbidden(string code, string message) => new(403, code, message);
}

/// <summary>Raised when a provider call fails. Message is safe to show; details stay in logs.</summary>
public class ProviderException(string provider, string message, int? httpStatus = null, string? providerCode = null, bool outcomeUnknown = false)
    : Exception($"{provider}: {message}")
{
    public string Provider { get; } = provider;
    public int? HttpStatus { get; } = httpStatus;
    public string? ProviderCode { get; } = providerCode;
    /// <summary>True for timeouts / 5xx / network errors where the request may or may not have taken effect.</summary>
    public bool OutcomeUnknown { get; } = outcomeUnknown;
    public string SafeMessage { get; } = message;
}

public class GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger, IProblemDetailsService problemDetails, IHostEnvironment env) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext http, Exception ex, CancellationToken ct)
    {
        int status;
        string title;
        string? code;

        switch (ex)
        {
            case AppException app:
                status = app.Status; title = app.Message; code = app.Code;
                break;
            case ProviderException p:
                logger.LogWarning(ex, "Provider error from {Provider} (HTTP {Status}, code {Code}): {Reason}",
                    p.Provider, p.HttpStatus, p.ProviderCode, p.SafeMessage);
                status = StatusCodes.Status502BadGateway;
                // Our provider messages are written to be safe to show (no keys, no raw responses),
                // so tell the user what actually went wrong instead of a generic line.
                title = p.OutcomeUnknown
                    ? $"{p.Provider} is not responding right now. Please try again shortly."
                    : p.SafeMessage;
                code = p.HttpStatus is 401 or 403 ? "provider_auth_failed" : "provider_error";
                break;
            case Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException:
                status = StatusCodes.Status409Conflict;
                title = "Your balance changed while this was happening. Please try again.";
                code = "concurrent_update";
                break;
            case OperationCanceledException when http.RequestAborted.IsCancellationRequested:
                return true;
            default:
                logger.LogError(ex, "Unhandled error on {Method} {Path}", http.Request.Method, http.Request.Path);
                status = StatusCodes.Status500InternalServerError;
                // In development, show the real error in the app so it's easy to report. Never in production.
                title = env.IsDevelopment()
                    ? $"[dev] {ex.GetType().Name}: {ex.Message}"
                    : "Something went wrong on our side. Please try again.";
                code = "server_error";
                break;
        }

        http.Response.StatusCode = status;
        var pd = new ProblemDetails { Status = status, Title = title, Type = $"https://paysplit.app/errors/{code}" };
        pd.Extensions["code"] = code;
        pd.Extensions["traceId"] = http.TraceIdentifier;
        return await problemDetails.TryWriteAsync(new ProblemDetailsContext { HttpContext = http, ProblemDetails = pd, Exception = ex });
    }
}

public static class ClaimsExtensions
{
    public static Guid GetUserId(this ClaimsPrincipal user)
    {
        var sub = user.FindFirstValue("sub") ?? user.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.TryParse(sub, out var id) ? id : throw new AppException(401, "unauthorized", "You are not signed in.");
    }
}

public static class MoneyFormat
{
    private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;

    /// <summary>₦1,500.50 for UI and emails.</summary>
    public static string Naira(long kobo) => "₦" + (kobo / 100m).ToString("N2", Culture);

    /// <summary>NGN 1,500.50 for PDFs (fonts may not have the ₦ glyph).</summary>
    public static string Ngn(long kobo) => "NGN " + (kobo / 100m).ToString("N2", Culture);

    public static long ToKobo(decimal naira)
    {
        var kobo = naira * 100m;
        if (kobo != decimal.Truncate(kobo))
            throw new ArgumentException($"Amount {naira} has more than 2 decimal places.");
        return (long)kobo;
    }

    public static decimal ToNaira(long kobo) => kobo / 100m;
}

public static class AppTime
{
    /// <summary>Pay days and cycles follow Nigerian time (WAT).</summary>
    public static readonly TimeZoneInfo Lagos = LoadLagos();

    private static TimeZoneInfo LoadLagos()
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById("Africa/Lagos"); }
        catch (TimeZoneNotFoundException)
        {
            // Containers without tzdata: WAT is UTC+1 with no daylight saving.
            return TimeZoneInfo.CreateCustomTimeZone("WAT", TimeSpan.FromHours(1), "West Africa Time", "WAT");
        }
    }

    public static DateTime ToLagos(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Lagos);

    public static DateTime LagosToUtc(DateTime lagosLocal) =>
        TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(lagosLocal, DateTimeKind.Unspecified), Lagos);

    public static DateTime UtcNow(this TimeProvider clock) => clock.GetUtcNow().UtcDateTime;
}

public record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount)
{
    public int TotalPages => PageSize == 0 ? 0 : (int)Math.Ceiling(TotalCount / (double)PageSize);
}

public static class Paging
{
    public static (int page, int size) Normalize(int? page, int? size)
        => (Math.Max(1, page ?? 1), Math.Clamp(size ?? 20, 1, 100));
}

public static class Masking
{
    public static string Last4(string value) =>
        value.Length <= 4 ? value : new string('*', value.Length - 4) + value[^4..];

    public static string Email(string email)
    {
        var at = email.IndexOf('@');
        if (at <= 1) return email;
        return email[0] + new string('*', Math.Min(at - 1, 6)) + email[at..];
    }
}
