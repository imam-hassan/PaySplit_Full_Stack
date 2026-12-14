using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using PaySplit.Api.Common;
using PaySplit.Api.Options;

namespace PaySplit.Api.Integrations.Monnify;

public record MonnifyBank(string Name, string Code);

public record MonnifyAccount(string BankCode, string BankName, string AccountNumber, string AccountName);

public record MonnifyReservedAccount(string AccountReference, string? ReservationReference, string AccountName, IReadOnlyList<MonnifyAccount> Accounts);

public record MonnifyTransaction(
    string TransactionReference,
    string? PaymentReference,
    decimal AmountPaid,
    decimal? SettlementAmount,
    string PaymentStatus,
    string? ProductType,
    string? ProductReference,
    DateTime? PaidOn,
    string? Currency,
    string? SenderName);

public record MonnifyNameEnquiry(string AccountNumber, string AccountName, string BankCode);

public record MonnifyTransferRequest(
    decimal Amount,
    string Reference,
    string Narration,
    string DestinationBankCode,
    string DestinationAccountNumber,
    string DestinationAccountName);

public record MonnifyTransferResult(string Reference, string Status, string? TransactionReference, decimal? Fee, decimal Amount);

public interface IMonnifyClient
{
    Task<MonnifyReservedAccount> CreateReservedAccountAsync(string accountReference, string accountName, string customerEmail,
        string customerName, string? bvn, string? nin, CancellationToken ct);
    Task<MonnifyReservedAccount?> GetReservedAccountAsync(string accountReference, CancellationToken ct);
    Task<MonnifyTransaction?> GetTransactionAsync(string transactionReference, CancellationToken ct);
    /// <summary>Recent PAID transaction references on a reserved account (safety net for missed webhooks).</summary>
    Task<IReadOnlyList<string>> GetReservedAccountTransactionRefsAsync(string accountReference, CancellationToken ct);
    Task<IReadOnlyList<MonnifyBank>> GetBanksAsync(CancellationToken ct);
    Task<MonnifyNameEnquiry> ValidateAccountAsync(string accountNumber, string bankCode, CancellationToken ct);
    Task<MonnifyTransferResult> InitiateTransferAsync(MonnifyTransferRequest request, CancellationToken ct);
    /// <summary>Returns null when Monnify has no transfer with this reference.</summary>
    Task<MonnifyTransferResult?> GetTransferStatusAsync(string reference, CancellationToken ct);
    bool VerifyWebhookSignature(string rawBody, string? signature);
}

/// <summary>
/// Thin, defensive Monnify client. Every Monnify response is wrapped in
/// { requestSuccessful, responseMessage, responseCode, responseBody }.
/// Network errors, timeouts and 5xx are reported as "outcome unknown" so callers never assume failure.
/// </summary>
public class MonnifyClient(HttpClient http, IOptions<MonnifyOptions> options, ILogger<MonnifyClient> logger) : IMonnifyClient
{
    private const string Provider = "Monnify";
    private static readonly SemaphoreSlim TokenLock = new(1, 1);
    private static string? _token;
    private static DateTime _tokenExpiresAt;

    private readonly MonnifyOptions _o = options.Value;

    public async Task<MonnifyReservedAccount> CreateReservedAccountAsync(string accountReference, string accountName,
        string customerEmail, string customerName, string? bvn, string? nin, CancellationToken ct)
    {
        var body = new Dictionary<string, object?>
        {
            ["accountReference"] = accountReference,
            ["accountName"] = accountName,
            ["currencyCode"] = "NGN",
            ["contractCode"] = _o.ContractCode,
            ["customerEmail"] = customerEmail,
            ["customerName"] = customerName,
            ["getAllAvailableBanks"] = true,
        };
        if (!string.IsNullOrEmpty(bvn)) body["bvn"] = bvn;
        if (!string.IsNullOrEmpty(nin)) body["nin"] = nin;

        var result = await SendAsync(HttpMethod.Post, "/api/v2/bank-transfer/reserved-accounts", body, ct);
        return ParseReservedAccount(result);
    }

    public async Task<MonnifyReservedAccount?> GetReservedAccountAsync(string accountReference, CancellationToken ct)
    {
        try
        {
            var result = await SendAsync(HttpMethod.Get, $"/api/v2/bank-transfer/reserved-accounts/{Uri.EscapeDataString(accountReference)}", null, ct);
            return ParseReservedAccount(result);
        }
        catch (ProviderException ex) when (IsNotFound(ex))
        {
            return null;
        }
    }

    public async Task<MonnifyTransaction?> GetTransactionAsync(string transactionReference, CancellationToken ct)
    {
        try
        {
            var r = await SendAsync(HttpMethod.Get, $"/api/v2/transactions/{Uri.EscapeDataString(transactionReference)}", null, ct);
            var product = r.TryGetProperty("product", out var p) && p.ValueKind == JsonValueKind.Object ? p : default;
            return new MonnifyTransaction(
                Str(r, "transactionReference") ?? transactionReference,
                Str(r, "paymentReference"),
                Dec(r, "amountPaid") ?? 0,
                Dec(r, "settlementAmount"),
                Str(r, "paymentStatus") ?? "UNKNOWN",
                product.ValueKind == JsonValueKind.Object ? Str(product, "type") : null,
                product.ValueKind == JsonValueKind.Object ? Str(product, "reference") : null,
                ParseDate(Str(r, "paidOn")),
                Str(r, "currency") ?? Str(r, "currencyCode"),
                SenderFrom(r));
        }
        catch (ProviderException ex) when (IsNotFound(ex))
        {
            return null;
        }
    }

    public async Task<IReadOnlyList<string>> GetReservedAccountTransactionRefsAsync(string accountReference, CancellationToken ct)
    {
        var r = await SendAsync(HttpMethod.Get,
            $"/api/v1/bank-transfer/reserved-accounts/transactions?accountReference={Uri.EscapeDataString(accountReference)}&page=0&size=20", null, ct);
        if (!r.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array) return [];
        return content.EnumerateArray()
            .Where(t => string.Equals(Str(t, "paymentStatus"), "PAID", StringComparison.OrdinalIgnoreCase))
            .Select(t => Str(t, "transactionReference"))
            .Where(s => !string.IsNullOrEmpty(s))
            .Select(s => s!)
            .ToList();
    }

    public async Task<IReadOnlyList<MonnifyBank>> GetBanksAsync(CancellationToken ct)
    {
        var r = await SendAsync(HttpMethod.Get, "/api/v1/banks", null, ct);
        if (r.ValueKind != JsonValueKind.Array) return [];
        return r.EnumerateArray()
            .Select(b => new MonnifyBank(Str(b, "name") ?? "", Str(b, "code") ?? ""))
            .Where(b => b.Code.Length > 0)
            .OrderBy(b => b.Name)
            .ToList();
    }

    public async Task<MonnifyNameEnquiry> ValidateAccountAsync(string accountNumber, string bankCode, CancellationToken ct)
    {
        var path = $"/api/v2/disbursements/account/validate?accountNumber={Uri.EscapeDataString(accountNumber)}&bankCode={Uri.EscapeDataString(bankCode)}";
        var r = await SendAsync(HttpMethod.Get, path, null, ct);
        var name = Str(r, "accountName");
        if (string.IsNullOrWhiteSpace(name))
            throw new ProviderException(Provider, "Could not confirm the account name.");
        return new MonnifyNameEnquiry(Str(r, "accountNumber") ?? accountNumber, name, Str(r, "bankCode") ?? bankCode);
    }

    public async Task<MonnifyTransferResult> InitiateTransferAsync(MonnifyTransferRequest t, CancellationToken ct)
    {
        var body = new Dictionary<string, object?>
        {
            ["amount"] = t.Amount,
            ["reference"] = t.Reference,
            ["narration"] = t.Narration,
            ["destinationBankCode"] = t.DestinationBankCode,
            ["destinationAccountNumber"] = t.DestinationAccountNumber,
            ["destinationAccountName"] = t.DestinationAccountName,
            ["currency"] = "NGN",
            ["sourceAccountNumber"] = _o.WalletAccountNumber,
        };
        var r = await SendAsync(HttpMethod.Post, "/api/v2/disbursements/single", body, ct);
        return ParseTransfer(r, t.Reference);
    }

    public async Task<MonnifyTransferResult?> GetTransferStatusAsync(string reference, CancellationToken ct)
    {
        try
        {
            var r = await SendAsync(HttpMethod.Get, $"/api/v2/disbursements/single/summary?reference={Uri.EscapeDataString(reference)}", null, ct);
            return ParseTransfer(r, reference);
        }
        catch (ProviderException ex) when (IsNotFound(ex))
        {
            return null;
        }
    }

    /// <summary>monnify-signature = hex(HMAC-SHA512(clientSecret, rawBody)). Compared in constant time.</summary>
    public bool VerifyWebhookSignature(string rawBody, string? signature)
    {
        if (string.IsNullOrWhiteSpace(signature)) return false;
        using var hmac = new HMACSHA512(Encoding.UTF8.GetBytes(_o.SecretKey));
        var computed = Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(rawBody))).ToLowerInvariant();
        return CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(computed),
            Encoding.ASCII.GetBytes(signature.Trim().ToLowerInvariant()));
    }

    // ---------- plumbing ----------

    private async Task<JsonElement> SendAsync(HttpMethod method, string path, object? body, CancellationToken ct, bool isRetry = false)
    {
        var token = await GetTokenAsync(ct);
        using var req = new HttpRequestMessage(method, path);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null) req.Content = JsonContent.Create(body);

        HttpResponseMessage res;
        try
        {
            res = await http.SendAsync(req, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            logger.LogWarning(ex, "Monnify {Method} {Path} failed without a response", method, StripQuery(path));
            throw new ProviderException(Provider, "No response from Monnify.", outcomeUnknown: true);
        }

        using (res)
        {
            if (res.StatusCode == HttpStatusCode.Unauthorized && !isRetry)
            {
                _token = null;
                return await SendAsync(method, path, body, ct, isRetry: true);
            }

            var text = await res.Content.ReadAsStringAsync(ct);
            var status = (int)res.StatusCode;

            if (status >= 500)
            {
                logger.LogWarning("Monnify {Method} {Path} returned {Status}", method, StripQuery(path), status);
                throw new ProviderException(Provider, "Monnify had a server error.", status, outcomeUnknown: true);
            }

            JsonElement root;
            try { root = JsonDocument.Parse(string.IsNullOrWhiteSpace(text) ? "{}" : text).RootElement.Clone(); }
            catch (JsonException)
            {
                throw new ProviderException(Provider, "Unreadable response from Monnify.", status, outcomeUnknown: status is >= 200 and < 300);
            }

            var ok = root.TryGetProperty("requestSuccessful", out var s) && s.ValueKind == JsonValueKind.True;
            var code = Str(root, "responseCode");
            var message = Str(root, "responseMessage") ?? res.ReasonPhrase ?? "Unknown error";

            if (!res.IsSuccessStatusCode || !ok)
            {
                logger.LogInformation("Monnify {Method} {Path} rejected: {Status} {Code} {Message}", method, StripQuery(path), status, code, message);
                throw new ProviderException(Provider, message, status, code);
            }

            return root.TryGetProperty("responseBody", out var b) ? b : default;
        }
    }

    private async Task<string> GetTokenAsync(CancellationToken ct)
    {
        if (_token is not null && DateTime.UtcNow < _tokenExpiresAt) return _token;

        await TokenLock.WaitAsync(ct);
        try
        {
            if (_token is not null && DateTime.UtcNow < _tokenExpiresAt) return _token;

            using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login");
            var basic = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{_o.ApiKey}:{_o.SecretKey}"));
            req.Headers.Authorization = new AuthenticationHeaderValue("Basic", basic);

            HttpResponseMessage res;
            try { res = await http.SendAsync(req, ct); }
            catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
            {
                throw new ProviderException(Provider, "Could not reach Monnify to sign in.", outcomeUnknown: false);
            }

            using (res)
            {
                var text = await res.Content.ReadAsStringAsync(ct);
                if (!res.IsSuccessStatusCode)
                    throw new ProviderException(Provider, "Monnify rejected our API credentials.", (int)res.StatusCode);

                string? token = null;
                var expiresIn = 3000;
                try
                {
                    var root = JsonDocument.Parse(text).RootElement;
                    if (root.TryGetProperty("responseBody", out var body) && body.ValueKind == JsonValueKind.Object)
                    {
                        token = Str(body, "accessToken");
                        if (body.TryGetProperty("expiresIn", out var e) && e.TryGetInt32(out var secs)) expiresIn = secs;
                    }
                }
                catch (JsonException) { /* handled below */ }
                if (string.IsNullOrEmpty(token))
                    throw new ProviderException(Provider, "Monnify sign-in failed. Check Monnify:ApiKey and Monnify:SecretKey.", (int)res.StatusCode);
                _token = token;
                // Refresh a minute early.
                _tokenExpiresAt = DateTime.UtcNow.AddSeconds(Math.Max(60, expiresIn - 60));
                return _token!;
            }
        }
        finally
        {
            TokenLock.Release();
        }
    }

    private static MonnifyReservedAccount ParseReservedAccount(JsonElement r)
    {
        var accounts = new List<MonnifyAccount>();
        if (r.TryGetProperty("accounts", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var a in arr.EnumerateArray())
                accounts.Add(new MonnifyAccount(Str(a, "bankCode") ?? "", Str(a, "bankName") ?? "", Str(a, "accountNumber") ?? "", Str(a, "accountName") ?? ""));
        }
        else if (Str(r, "accountNumber") is { } single)
        {
            accounts.Add(new MonnifyAccount(Str(r, "bankCode") ?? "", Str(r, "bankName") ?? "", single, Str(r, "accountName") ?? ""));
        }

        return new MonnifyReservedAccount(Str(r, "accountReference") ?? "", Str(r, "reservationReference"), Str(r, "accountName") ?? "", accounts);
    }

    /// <summary>Sender's account name from a collection, if Monnify includes it.</summary>
    private static string? SenderFrom(JsonElement r)
    {
        if (r.TryGetProperty("accountPayments", out var ap) && ap.ValueKind == JsonValueKind.Array && ap.GetArrayLength() > 0)
            return Str(ap[0], "accountName");
        if (r.TryGetProperty("accountDetails", out var ad) && ad.ValueKind == JsonValueKind.Object)
            return Str(ad, "accountName");
        return null;
    }

    private static MonnifyTransferResult ParseTransfer(JsonElement r, string reference) => new(
        Str(r, "reference") ?? reference,
        (Str(r, "status") ?? "UNKNOWN").ToUpperInvariant(),
        Str(r, "transactionReference"),
        Dec(r, "totalFee") ?? Dec(r, "fee"),
        Dec(r, "amount") ?? 0);

    private static bool IsNotFound(ProviderException ex)
    {
        if (ex.OutcomeUnknown) return false;
        if (ex.HttpStatus == 404) return true;
        var m = ex.SafeMessage.ToLowerInvariant();
        return m.Contains("not found") || m.Contains("could not find") || m.Contains("does not exist") || m.Contains("no transaction");
    }

    internal static string? Str(JsonElement e, string name)
    {
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out var v)) return null;
        return v.ValueKind switch
        {
            JsonValueKind.String => v.GetString(),
            JsonValueKind.Number => v.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => null,
        };
    }

    internal static decimal? Dec(JsonElement e, string name)
    {
        var s = Str(e, name);
        return decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d : null;
    }

    internal static DateTime? ParseDate(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        string[] formats = ["yyyy-MM-dd HH:mm:ss.fff", "yyyy-MM-dd HH:mm:ss", "dd/MM/yyyy hh:mm:ss tt", "yyyy-MM-dd'T'HH:mm:ss.fff", "yyyy-MM-dd'T'HH:mm:ss"];
        // Monnify timestamps are Nigerian local time.
        if (DateTime.TryParseExact(s, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var local))
            return AppTime.LagosToUtc(local);
        return DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var any)
            ? any : null;
    }

    private static string StripQuery(string path) => path.Split('?')[0];
}
