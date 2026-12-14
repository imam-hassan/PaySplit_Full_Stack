using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using PaySplit.Api.Common;
using PaySplit.Api.Contracts;
using PaySplit.Api.Data;
using PaySplit.Api.Domain;
using PaySplit.Api.Integrations.Monnify;

namespace PaySplit.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/banks")]
public class BanksController(IMonnifyClient monnify, IMemoryCache cache) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<List<BankDto>>> List(CancellationToken ct)
    {
        var banks = await cache.GetOrCreateAsync("monnify:banks", async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(12);
            return await monnify.GetBanksAsync(ct);
        });
        return Ok(banks!.Select(b => new BankDto(b.Name, b.Code)).ToList());
    }
}

[ApiController]
[Authorize]
[Route("api/beneficiaries")]
public class BeneficiariesController(AppDbContext db, IMonnifyClient monnify, IMemoryCache cache, TimeProvider clock) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<List<BeneficiaryDto>>> List(CancellationToken ct)
    {
        var userId = User.GetUserId();
        var list = await db.Beneficiaries.AsNoTracking()
            .Where(b => b.UserId == userId && !b.IsDeleted)
            .OrderBy(b => b.Nickname)
            .Select(b => new BeneficiaryDto(b.Id, b.Nickname, b.AccountName, b.AccountNumber, b.BankCode, b.BankName,
                db.SplitRules.Count(r => r.BeneficiaryId == b.Id && r.IsActive),
                db.Transfers.Where(t => t.BeneficiaryId == b.Id && t.Status == TransferStatus.Succeeded).Sum(t => (long?)t.Amount) ?? 0,
                b.CreatedAt, b.Category, b.Narration))
            .ToListAsync(ct);
        return list;
    }

    /// <summary>Name enquiry: shows the real account name before the user saves a beneficiary.</summary>
    [HttpGet("resolve")]
    [EnableRateLimiting("lookup")]
    public async Task<ActionResult<ResolveAccountResponse>> Resolve([FromQuery] string accountNumber, [FromQuery] string bankCode, CancellationToken ct)
    {
        ValidateAccount(accountNumber, bankCode);
        var result = await monnify.ValidateAccountAsync(accountNumber, bankCode, ct);
        return new ResolveAccountResponse(result.AccountNumber, result.AccountName, result.BankCode, await BankNameAsync(bankCode, ct));
    }

    [HttpPost]
    [EnableRateLimiting("lookup")]
    public async Task<ActionResult<BeneficiaryDto>> Create(CreateBeneficiaryRequest req, CancellationToken ct)
    {
        var userId = User.GetUserId();
        ValidateAccount(req.AccountNumber, req.BankCode);

        var duplicate = await db.Beneficiaries.AnyAsync(b => b.UserId == userId && !b.IsDeleted
            && b.BankCode == req.BankCode && b.AccountNumber == req.AccountNumber, ct);
        if (duplicate) throw AppException.Conflict("beneficiary_exists", "You already saved this account.");

        // The account name always comes from the bank, never from the client.
        var resolved = await monnify.ValidateAccountAsync(req.AccountNumber, req.BankCode, ct);
        var b = new Beneficiary
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Nickname = req.Nickname.Trim(),
            AccountName = resolved.AccountName,
            AccountNumber = req.AccountNumber,
            BankCode = req.BankCode,
            BankName = await BankNameAsync(req.BankCode, ct),
            Category = CategoryOrOther(req.Category),
            Narration = string.IsNullOrWhiteSpace(req.Narration) ? null : req.Narration.Trim(),
            CreatedAt = clock.UtcNow(),
        };
        db.Beneficiaries.Add(b);
        await db.SaveChangesAsync(ct);
        return CreatedAtAction(nameof(List), new BeneficiaryDto(b.Id, b.Nickname, b.AccountName, b.AccountNumber, b.BankCode, b.BankName, 0, 0, b.CreatedAt, b.Category, b.Narration));
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<BeneficiaryDto>> Update(Guid id, UpdateBeneficiaryRequest req, CancellationToken ct)
    {
        var b = await FindAsync(id, ct);
        b.Nickname = req.Nickname.Trim();
        await db.SaveChangesAsync(ct);
        var rules = await db.SplitRules.CountAsync(r => r.BeneficiaryId == b.Id && r.IsActive, ct);
        var received = await db.Transfers.Where(t => t.BeneficiaryId == b.Id && t.Status == TransferStatus.Succeeded).SumAsync(t => (long?)t.Amount, ct) ?? 0;
        return new BeneficiaryDto(b.Id, b.Nickname, b.AccountName, b.AccountNumber, b.BankCode, b.BankName, rules, received, b.CreatedAt, b.Category, b.Narration);
    }

    /// <summary>Beneficiaries use the same categories as wallets; anything unknown becomes "Other".</summary>
    private static string CategoryOrOther(string? category)
    {
        var match = WalletOptions.Categories.FirstOrDefault(c => string.Equals(c, category?.Trim(), StringComparison.OrdinalIgnoreCase));
        return match ?? "Other";
    }

    /// <summary>Soft delete (history keeps pointing at it) and switch off any rules that pay this person.</summary>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var b = await FindAsync(id, ct);
        b.IsDeleted = true;
        var rules = await db.SplitRules.Where(r => r.BeneficiaryId == id && r.IsActive).ToListAsync(ct);
        foreach (var r in rules) { r.IsActive = false; r.UpdatedAt = clock.UtcNow(); }
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    private async Task<Beneficiary> FindAsync(Guid id, CancellationToken ct)
    {
        var userId = User.GetUserId();
        return await db.Beneficiaries.SingleOrDefaultAsync(b => b.Id == id && b.UserId == userId && !b.IsDeleted, ct)
               ?? throw AppException.NotFound("Beneficiary");
    }

    private async Task<string> BankNameAsync(string code, CancellationToken ct)
    {
        var banks = await cache.GetOrCreateAsync("monnify:banks", async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(12);
            return await monnify.GetBanksAsync(ct);
        });
        return banks?.FirstOrDefault(b => b.Code == code)?.Name
               ?? throw AppException.BadRequest("unknown_bank", "We don't recognise that bank.");
    }

    private static void ValidateAccount(string accountNumber, string bankCode)
    {
        if (accountNumber is not { Length: 10 } || !accountNumber.All(char.IsAsciiDigit))
            throw AppException.BadRequest("invalid_account_number", "Account number must be 10 digits.");
        if (string.IsNullOrWhiteSpace(bankCode) || bankCode.Length > 10 || !bankCode.All(char.IsAsciiLetterOrDigit))
            throw AppException.BadRequest("invalid_bank_code", "Choose a bank from the list.");
    }
}
