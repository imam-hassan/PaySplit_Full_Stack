using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PaySplit.Api.Common;
using PaySplit.Api.Contracts;
using PaySplit.Api.Data;
using PaySplit.Api.Domain;
using PaySplit.Api.Services;

namespace PaySplit.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/savings")]
public class SavingsController(AppDbContext db, LedgerService ledger, NotificationService notifications, TimeProvider clock) : ControllerBase
{
    private const int MaxWallets = 10;

    [HttpGet]
    public async Task<ActionResult<List<SavingsWalletDto>>> List([FromQuery] bool includeArchived, CancellationToken ct)
    {
        var userId = User.GetUserId();
        var wallets = await db.SavingsWallets.AsNoTracking().Include(w => w.LedgerAccount)
            .Where(w => w.UserId == userId && (includeArchived || !w.IsArchived))
            .OrderBy(w => w.CreatedAt)
            .ToListAsync(ct);
        var ruleCounts = await RuleCountsAsync(userId, ct);
        return wallets.Select(w => w.ToDto(ruleCounts.GetValueOrDefault(w.Id))).ToList();
    }

    /// <summary>Choices for the Create Wallet form.</summary>
    [HttpGet("options")]
    public ActionResult<WalletOptionsDto> Options() => new WalletOptionsDto(WalletOptions.Categories, WalletOptions.Colors);

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<SavingsWalletDto>> Get(Guid id, CancellationToken ct)
    {
        var wallet = await FindAsync(id, ct);
        return wallet.ToDto((await RuleCountsAsync(wallet.UserId, ct)).GetValueOrDefault(wallet.Id));
    }

    /// <summary>
    /// For the wallet page: everything ever split into this wallet, and everything moved back to the
    /// salary account. Both come straight from the ledger, so they always match the history below.
    /// </summary>
    [HttpGet("{id:guid}/summary")]
    public async Task<ActionResult<WalletSummaryDto>> Summary(Guid id, CancellationToken ct)
    {
        var wallet = await FindAsync(id, ct);
        var totals = await db.LedgerTransactions.AsNoTracking()
            .Where(t => t.SavingsWalletId == wallet.Id
                        && (t.Type == LedgerTransactionType.SavingsAllocation || t.Type == LedgerTransactionType.SavingsWithdrawal))
            .GroupBy(t => t.Type)
            .Select(g => new { Type = g.Key, Total = g.Sum(t => t.Amount) })
            .ToListAsync(ct);
        return new WalletSummaryDto(
            totals.Where(x => x.Type == LedgerTransactionType.SavingsAllocation).Sum(x => x.Total),
            totals.Where(x => x.Type == LedgerTransactionType.SavingsWithdrawal).Sum(x => x.Total));
    }

    [HttpPost]
    public async Task<ActionResult<SavingsWalletDto>> Create(CreateSavingsWalletRequest req, CancellationToken ct)
    {
        var userId = User.GetUserId();
        if (await db.SavingsWallets.CountAsync(w => w.UserId == userId && !w.IsArchived, ct) >= MaxWallets)
            throw AppException.BadRequest("too_many_wallets", $"You can have up to {MaxWallets} savings wallets.");

        var account = ledger.CreateAccount(userId, LedgerAccountType.Savings, $"Wallet: {req.Name.Trim()}");
        var wallet = new SavingsWallet
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Name = req.Name.Trim(),
            Category = Pick(req.Category, WalletOptions.Categories, "category"),
            AccentColor = Pick(req.AccentColor, WalletOptions.Colors, "accent colour"),
            TargetAmount = req.TargetAmount,
            LedgerAccountId = account.Id,
            LedgerAccount = account,
            CreatedAt = clock.UtcNow(),
        };
        db.SavingsWallets.Add(wallet);
        await db.SaveChangesAsync(ct);
        return CreatedAtAction(nameof(Get), new { id = wallet.Id }, wallet.ToDto());
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<SavingsWalletDto>> Update(Guid id, UpdateSavingsWalletRequest req, CancellationToken ct)
    {
        var wallet = await FindAsync(id, ct);
        wallet.Name = req.Name.Trim();
        wallet.Category = Pick(req.Category ?? wallet.Category, WalletOptions.Categories, "category");
        wallet.AccentColor = Pick(req.AccentColor ?? wallet.AccentColor, WalletOptions.Colors, "accent colour");
        wallet.TargetAmount = req.TargetAmount;
        await db.SaveChangesAsync(ct);
        return wallet.ToDto((await RuleCountsAsync(wallet.UserId, ct)).GetValueOrDefault(wallet.Id));
    }

    /// <summary>Moves savings back to the collection account. Internal move, so no KYC gate needed.</summary>
    [HttpPost("{id:guid}/withdraw")]
    public async Task<ActionResult<SavingsWalletDto>> Withdraw(Guid id, WithdrawSavingsRequest req,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey, CancellationToken ct)
    {
        var userId = User.GetUserId();
        var wallet = await FindAsync(id, ct);
        var collection = await ledger.GetUserAccountAsync(userId, LedgerAccountType.Collection, ct);

        // The client's Idempotency-Key makes a double-click or retry harmless: the ledger reference is unique.
        var key = string.IsNullOrWhiteSpace(idempotencyKey) ? Guid.NewGuid().ToString("N") : idempotencyKey.Trim();
        if (key.Length > 64) throw AppException.BadRequest("invalid_idempotency_key", "Idempotency-Key is too long.");

        try
        {
            await ledger.MoveAsync(wallet.LedgerAccountId, collection.Id, req.Amount,
                $"savings-withdraw:{userId:N}:{key}", LedgerTransactionType.SavingsWithdrawal, userId,
                $"Withdrawn from {wallet.Name}", ct, savingsWalletId: wallet.Id);
        }
        catch (DuplicatePostingException)
        {
            return wallet.ToDto(); // already done
        }

        await notifications.NotifyAsync(userId, NotificationType.SavingsWithdrawal, "Savings withdrawn",
            $"{MoneyFormat.Naira(req.Amount)} moved from {wallet.Name} to your collection account.", "/savings", email: false, ct: ct);
        await db.SaveChangesAsync(ct);
        return wallet.ToDto();
    }

    /// <summary>Archive an empty wallet and switch off rules that feed it.</summary>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Archive(Guid id, CancellationToken ct)
    {
        var wallet = await FindAsync(id, ct);
        if (wallet.LedgerAccount!.Balance != 0)
            throw AppException.Conflict("wallet_not_empty", "Withdraw the balance before removing this wallet.");
        wallet.IsArchived = true;
        var rules = await db.SplitRules.Where(r => r.SavingsWalletId == id && r.IsActive).ToListAsync(ct);
        foreach (var r in rules) { r.IsActive = false; r.UpdatedAt = clock.UtcNow(); }
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    private static string Pick(string? value, string[] allowed, string what)
    {
        if (string.IsNullOrWhiteSpace(value)) return allowed[0];
        return allowed.FirstOrDefault(a => string.Equals(a, value.Trim(), StringComparison.OrdinalIgnoreCase))
               ?? throw AppException.BadRequest("invalid_wallet_option", $"Choose a {what} from the list.");
    }

    private Task<Dictionary<Guid, int>> RuleCountsAsync(Guid userId, CancellationToken ct) =>
        db.SplitRules.Where(r => r.UserId == userId && r.IsActive && r.SavingsWalletId != null)
            .GroupBy(r => r.SavingsWalletId!.Value)
            .Select(g => new { Id = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Id, x => x.Count, ct);

    private async Task<SavingsWallet> FindAsync(Guid id, CancellationToken ct)
    {
        var userId = User.GetUserId();
        return await db.SavingsWallets.Include(w => w.LedgerAccount)
                   .SingleOrDefaultAsync(w => w.Id == id && w.UserId == userId && !w.IsArchived, ct)
               ?? throw AppException.NotFound("Savings wallet");
    }
}
