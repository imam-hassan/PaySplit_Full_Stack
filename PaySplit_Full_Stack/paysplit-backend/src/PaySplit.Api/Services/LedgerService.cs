using Microsoft.EntityFrameworkCore;
using PaySplit.Api.Common;
using PaySplit.Api.Data;
using PaySplit.Api.Domain;

namespace PaySplit.Api.Services;

public record LedgerLine(Guid AccountId, long Amount);

public record LedgerPosting(
    string Reference,
    LedgerTransactionType Type,
    Guid? UserId,
    string Description,
    IReadOnlyList<LedgerLine> Lines,
    Guid? PayInId = null,
    Guid? SplitRunId = null,
    Guid? TransferId = null,
    Guid? SavingsWalletId = null);

/// <summary>
/// The only place balances change. Every posting:
///  - sums to zero (money is moved, never created or destroyed),
///  - has a unique reference (the same event can't be posted twice),
///  - never takes a user account below zero,
///  - bumps each account's Version so concurrent writers can't overwrite each other.
/// The caller saves the DbContext, ideally inside a transaction with the related business change.
/// </summary>
public class LedgerService(AppDbContext db, TimeProvider clock)
{
    public async Task<LedgerTransaction> PostAsync(LedgerPosting p, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(p.Reference)) throw new ArgumentException("Reference is required.");
        if (p.Lines.Count < 2) throw new ArgumentException("A posting needs at least two lines.");
        if (p.Lines.Any(l => l.Amount == 0)) throw new ArgumentException("Ledger lines cannot be zero.");
        if (p.Lines.Sum(l => l.Amount) != 0) throw new InvalidOperationException("Ledger posting does not balance.");

        var alreadyPosted = db.LedgerTransactions.Local.Any(t => t.Reference == p.Reference)
            || await db.LedgerTransactions.AnyAsync(t => t.Reference == p.Reference, ct);
        if (alreadyPosted)
            throw new DuplicatePostingException(p.Reference);

        var ids = p.Lines.Select(l => l.AccountId).Distinct().ToList();
        var accounts = await db.LedgerAccounts.Where(a => ids.Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct);
        if (accounts.Count != ids.Count) throw new InvalidOperationException("Unknown ledger account in posting.");

        // Check every resulting balance before touching anything.
        var projected = accounts.ToDictionary(kv => kv.Key, kv => kv.Value.Balance);
        foreach (var line in p.Lines)
        {
            projected[line.AccountId] = checked(projected[line.AccountId] + line.Amount);
            var acc = accounts[line.AccountId];
            if (!acc.AllowNegative && projected[line.AccountId] < 0)
                throw new AppException(409, "insufficient_funds",
                    $"Not enough money in {acc.Name}. Available: {MoneyFormat.Naira(acc.Balance)}.");
        }

        var now = clock.UtcNow();
        var txn = new LedgerTransaction
        {
            Id = Guid.NewGuid(),
            Reference = p.Reference,
            DisplayReference = NewDisplayReference(now),
            Type = p.Type,
            UserId = p.UserId,
            Description = p.Description,
            Amount = p.Lines.Where(l => l.Amount > 0).Sum(l => l.Amount),
            CreatedAt = now,
            PayInId = p.PayInId,
            SplitRunId = p.SplitRunId,
            TransferId = p.TransferId,
            SavingsWalletId = p.SavingsWalletId,
        };

        foreach (var line in p.Lines)
        {
            var acc = accounts[line.AccountId];
            acc.Balance += line.Amount;
            acc.Version++;
            txn.Entries.Add(new LedgerEntry
            {
                Id = Guid.NewGuid(),
                TransactionId = txn.Id,
                AccountId = acc.Id,
                Amount = line.Amount,
                BalanceAfter = acc.Balance,
                CreatedAt = now,
            });
        }

        db.LedgerTransactions.Add(txn);
        return txn;
    }

    private const string RefAlphabet = "23456789ABCDEFGHJKMNPQRSTVWXYZ"; // no 0/O, 1/I/L, U

    /// <summary>Human-friendly reference like "PS-20261210-7KQ2M9" (Lagos date + random part).</summary>
    public static string NewDisplayReference(DateTime utcNow)
    {
        Span<char> chars = stackalloc char[6];
        for (var i = 0; i < chars.Length; i++)
            chars[i] = RefAlphabet[System.Security.Cryptography.RandomNumberGenerator.GetInt32(RefAlphabet.Length)];
        return $"PS-{AppTime.ToLagos(utcNow):yyyyMMdd}-{new string(chars)}";
    }

    /// <summary>Move money between two accounts.</summary>
    public Task<LedgerTransaction> MoveAsync(Guid from, Guid to, long amount, string reference, LedgerTransactionType type,
        Guid? userId, string description, CancellationToken ct = default,
        Guid? payInId = null, Guid? splitRunId = null, Guid? transferId = null, Guid? savingsWalletId = null)
    {
        if (amount <= 0) throw new ArgumentOutOfRangeException(nameof(amount), "Amount must be positive.");
        return PostAsync(new LedgerPosting(reference, type, userId, description,
            [new LedgerLine(from, -amount), new LedgerLine(to, amount)],
            payInId, splitRunId, transferId, savingsWalletId), ct);
    }

    public LedgerAccount CreateAccount(Guid? userId, LedgerAccountType type, string name, bool allowNegative = false, Guid? id = null)
    {
        var acc = new LedgerAccount
        {
            Id = id ?? Guid.NewGuid(),
            UserId = userId,
            Type = type,
            Name = name,
            AllowNegative = allowNegative,
            CreatedAt = clock.UtcNow(),
        };
        db.LedgerAccounts.Add(acc);
        return acc;
    }

    public void CreateUserAccounts(Guid userId)
    {
        CreateAccount(userId, LedgerAccountType.Collection, "Collection account");
        CreateAccount(userId, LedgerAccountType.InTransit, "Transfers in progress");
    }

    public async Task<LedgerAccount> GetUserAccountAsync(Guid userId, LedgerAccountType type, CancellationToken ct = default)
    {
        if (type == LedgerAccountType.Savings) throw new ArgumentException("Use the savings wallet's account id.");
        return await db.LedgerAccounts.SingleOrDefaultAsync(a => a.UserId == userId && a.Type == type, ct)
               ?? throw new InvalidOperationException($"User {userId} has no {type} ledger account.");
    }

    public async Task EnsureSystemAccountsAsync(CancellationToken ct = default)
    {
        if (!await db.LedgerAccounts.AnyAsync(a => a.Id == SystemAccounts.ExternalInflowId, ct))
            CreateAccount(null, LedgerAccountType.ExternalInflow, "External inflow (Monnify collections)", true, SystemAccounts.ExternalInflowId);
        if (!await db.LedgerAccounts.AnyAsync(a => a.Id == SystemAccounts.ExternalPayoutsId, ct))
            CreateAccount(null, LedgerAccountType.ExternalPayouts, "External payouts (Monnify disbursements)", true, SystemAccounts.ExternalPayoutsId);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Audit check: the cached balance must equal the sum of entries, and the whole ledger must sum to zero.</summary>
    public async Task<LedgerAudit> AuditAsync(CancellationToken ct = default)
    {
        var sums = await db.LedgerEntries
            .GroupBy(e => e.AccountId)
            .Select(g => new { AccountId = g.Key, Sum = g.Sum(e => e.Amount) })
            .ToDictionaryAsync(x => x.AccountId, x => x.Sum, ct);
        var accounts = await db.LedgerAccounts.AsNoTracking().ToListAsync(ct);

        var mismatches = accounts
            .Where(a => a.Balance != sums.GetValueOrDefault(a.Id))
            .Select(a => new LedgerMismatch(a.Id, a.Name, a.Balance, sums.GetValueOrDefault(a.Id)))
            .ToList();

        return new LedgerAudit(accounts.Sum(a => a.Balance), mismatches);
    }
}

public record LedgerMismatch(Guid AccountId, string Name, long CachedBalance, long EntrySum);

public record LedgerAudit(long TotalOfAllBalances, IReadOnlyList<LedgerMismatch> Mismatches)
{
    public bool IsHealthy => TotalOfAllBalances == 0 && Mismatches.Count == 0;
}

public class DuplicatePostingException(string reference)
    : AppException(409, "duplicate_posting", $"Ledger reference '{reference}' was already posted.")
{
    public string Reference { get; } = reference;
}
