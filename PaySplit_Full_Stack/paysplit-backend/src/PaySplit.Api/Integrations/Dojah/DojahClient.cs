using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;
using PaySplit.Api.Common;
using PaySplit.Api.Domain;
using PaySplit.Api.Options;

namespace PaySplit.Api.Integrations.Dojah;

public record LivenessResult(bool Passed, double? Probability, bool FaceDetected);

public record IdentityMatchResult(bool Found, bool SelfieMatched, double? Confidence, string? FirstName, string? LastName, string? MiddleName);

public interface IDojahClient
{
    Task<LivenessResult> CheckLivenessAsync(string base64Image, CancellationToken ct);
    Task<IdentityMatchResult> VerifyIdWithSelfieAsync(KycIdType idType, string idNumber, string base64Selfie, CancellationToken ct);
    /// <summary>NIN lookup only, no selfie. Used while liveness is switched off.</summary>
    Task<IdentityMatchResult> LookupNinAsync(string nin, CancellationToken ct);
}

/// <summary>
/// Dojah: auth headers are "AppId" and "Authorization: {secret}" (no Bearer prefix).
/// Liveness:  POST /api/v1/ml/liveness        { image }
/// BVN+selfie: POST /api/v1/kyc/bvn/verify    { bvn, selfie_image }
/// NIN+selfie: POST /api/v1/kyc/nin/verify    { nin, selfie_image }
/// NIN only:   GET  /api/v1/kyc/nin?nin=...
/// Sandbox test values: BVN 22222222222, NIN 70123456789.
/// </summary>
public class DojahClient(HttpClient http, IOptions<DojahOptions> options, ILogger<DojahClient> logger) : IDojahClient
{
    private const string Provider = "Dojah";
    private readonly DojahOptions _o = options.Value;

    public async Task<LivenessResult> CheckLivenessAsync(string base64Image, CancellationToken ct)
    {
        var entity = await PostAsync("/api/v1/ml/liveness", new { image = base64Image }, ct);
        if (entity is null) return new LivenessResult(false, null, false);

        var e = entity.Value;
        var passed = false;
        double? probability = null;
        if (e.TryGetProperty("liveness", out var l) && l.ValueKind == JsonValueKind.Object)
        {
            passed = l.TryGetProperty("liveness_check", out var lc) && lc.ValueKind == JsonValueKind.True;
            probability = Num(l, "liveness_probability");
        }
        var face = e.TryGetProperty("face", out var f) && f.ValueKind == JsonValueKind.Object
                   && f.TryGetProperty("face_detected", out var fd) && fd.ValueKind == JsonValueKind.True;
        return new LivenessResult(passed, probability, face);
    }

    public async Task<IdentityMatchResult> VerifyIdWithSelfieAsync(KycIdType idType, string idNumber, string base64Selfie, CancellationToken ct)
    {
        object body = idType == KycIdType.BVN
            ? new { bvn = idNumber, selfie_image = base64Selfie }
            : new { nin = idNumber, selfie_image = base64Selfie };
        var path = idType == KycIdType.BVN ? "/api/v1/kyc/bvn/verify" : "/api/v1/kyc/nin/verify";

        var entity = await PostAsync(path, body, ct);
        if (entity is null) return new IdentityMatchResult(false, false, null, null, null, null);

        var e = entity.Value;
        var matched = false;
        double? confidence = null;
        if (e.TryGetProperty("selfie_verification", out var sv) && sv.ValueKind == JsonValueKind.Object)
        {
            matched = sv.TryGetProperty("match", out var m) && m.ValueKind == JsonValueKind.True;
            confidence = Num(sv, "confidence_value");
        }
        // Our own threshold on top of Dojah's "match" flag.
        if (confidence is not null && confidence < _o.SelfieMatchThreshold) matched = false;

        return new IdentityMatchResult(true, matched, confidence,
            Str(e, "first_name") ?? Str(e, "firstname"),
            Str(e, "last_name") ?? Str(e, "surname") ?? Str(e, "lastname"),
            Str(e, "middle_name") ?? Str(e, "middlename"));
    }

    public async Task<IdentityMatchResult> LookupNinAsync(string nin, CancellationToken ct)
    {
        var entity = await SendAsync(new HttpRequestMessage(HttpMethod.Get, $"/api/v1/kyc/nin?nin={Uri.EscapeDataString(nin)}"), "/api/v1/kyc/nin", ct);
        if (entity is null || entity.Value.ValueKind != JsonValueKind.Object)
            return new IdentityMatchResult(false, false, null, null, null, null);
        var e = entity.Value;
        var first = Str(e, "first_name") ?? Str(e, "firstname");
        var last = Str(e, "last_name") ?? Str(e, "surname") ?? Str(e, "lastname");
        if (string.IsNullOrWhiteSpace(first) && string.IsNullOrWhiteSpace(last))
            return new IdentityMatchResult(false, false, null, null, null, null);
        // No selfie in this mode, so "matched" is not meaningful.
        return new IdentityMatchResult(true, false, null, first, last, Str(e, "middle_name") ?? Str(e, "middlename"));
    }

    private Task<JsonElement?> PostAsync(string path, object body, CancellationToken ct)
        => SendAsync(new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) }, path, ct);

    /// <summary>Returns the "entity" object, or null when Dojah says the record was not found (404/400).</summary>
    private async Task<JsonElement?> SendAsync(HttpRequestMessage request, string path, CancellationToken ct)
    {
        using var req = request;
        req.Headers.TryAddWithoutValidation("AppId", _o.AppId);
        req.Headers.TryAddWithoutValidation("Authorization", _o.SecretKey);

        HttpResponseMessage res;
        try { res = await http.SendAsync(req, ct); }
        catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            logger.LogWarning(ex, "Dojah {Path} failed without a response", path);
            throw new ProviderException(Provider, "The verification service did not respond. Please try again.", outcomeUnknown: true);
        }

        using (res)
        {
            var text = await res.Content.ReadAsStringAsync(ct);
            var status = (int)res.StatusCode;

            if (status is 400 or 404)
            {
                // Dojah uses these for "ID not found" / bad image. Log the error text, never the request.
                logger.LogInformation("Dojah {Path} returned {Status}: {Error}", path, status, ExtractError(text));
                return null;
            }
            if (status is 401 or 403)
            {
                logger.LogError("Dojah {Path} returned {Status}: {Error}. Check Dojah:AppId and Dojah:SecretKey (sandbox keys with the sandbox URL).",
                    path, status, ExtractError(text));
                throw new ProviderException(Provider, "Identity verification isn't set up correctly (Dojah rejected the app's keys). Please contact support.", status);
            }
            if (status == 402)
                throw new ProviderException(Provider, "Verification service account needs funding.", status);
            if (status == 429)
                throw new ProviderException(Provider, "Verification service is busy. Please try again in a minute.", status);
            if (!res.IsSuccessStatusCode)
            {
                logger.LogWarning("Dojah {Path} returned {Status}: {Error}", path, status, ExtractError(text));
                throw new ProviderException(Provider, "Verification service error. Please try again.", status, outcomeUnknown: status >= 500);
            }

            try
            {
                using var doc = JsonDocument.Parse(text);
                return doc.RootElement.TryGetProperty("entity", out var entity) ? entity.Clone() : null;
            }
            catch (JsonException)
            {
                logger.LogWarning("Dojah {Path} returned {Status} with a body that isn't JSON: {Start}", path, status,
                    text.Length > 200 ? text[..200] : text);
                throw new ProviderException(Provider, "The verification service sent an unreadable reply. Please try again.", status);
            }
        }
    }

    private static string ExtractError(string text)
    {
        try
        {
            using var doc = JsonDocument.Parse(text);
            return Str(doc.RootElement, "error") ?? Str(doc.RootElement, "message") ?? "unknown";
        }
        catch (JsonException) { return "unreadable"; }
    }

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() : null;

    private static double? Num(JsonElement e, string name)
    {
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number) return v.GetDouble();
        return v.ValueKind == JsonValueKind.String && double.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;
    }
}
