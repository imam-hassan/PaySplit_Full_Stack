using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;
using PaySplit.Api.Options;

namespace PaySplit.Api.Services;

/// <summary>
/// BVN/NIN handling:
///  - Hash: keyed HMAC, so we can spot one ID used on two accounts without storing the ID.
///  - Protect/Unprotect: encryption (ASP.NET Data Protection) for the short time we need the raw ID
///    to open the collection account. It is wiped once the account exists.
/// </summary>
public class PiiProtector(IDataProtectionProvider provider, IOptions<SecurityOptions> options)
{
    private readonly IDataProtector _protector = provider.CreateProtector("PaySplit.Pii.v1");
    private readonly byte[] _hashKey = Encoding.UTF8.GetBytes(options.Value.PiiHashKey);

    public string Hash(string value)
    {
        using var hmac = new HMACSHA256(_hashKey);
        return Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(value.Trim())));
    }

    public string Protect(string value) => _protector.Protect(value);

    public string Unprotect(string value) => _protector.Unprotect(value);
}
