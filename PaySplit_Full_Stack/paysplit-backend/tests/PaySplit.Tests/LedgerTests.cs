using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PaySplit.Api.Common;
using PaySplit.Api.Data;
using PaySplit.Api.Domain;
using PaySplit.Api.Services;

namespace PaySplit.Tests;

public sealed class LedgerTests : IDisposable
{
    private readonly SqliteConnection _conn = new("DataSource=:memory:");
    private readonly Guid _user = Guid.NewGuid();

    public LedgerTests()
    {
        _conn.Open();
        using var db = NewDb();
        db.Database.EnsureCreated();
        var ledger = new LedgerService(db, TimeProvider.System);
        ledger.EnsureSystemAccountsAsync().GetAwaiter().GetResult();
        ledger.CreateUserAccounts(_user);
        db.SaveChanges();
    }

    private AppDbContext NewDb() => new(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_conn).Options);

    private static async Task<Guid> CollectionId(AppDbContext db, Guid user) =>
        (await db.LedgerAccounts.SingleAsync(a => a.UserId == user && a.Type == LedgerAccountType.Collection)).Id;

    [Fact]
    public async Task Pay_in_then_savings_keeps_every_balance_honest()
    {
        await using var db = NewDb();
        var ledger = new LedgerService(db, TimeProvider.System);
        var collection = await CollectionId(db, _user);
        var savings = ledger.CreateAccount(_user, LedgerAccountType.Savings, "Rainy day");

        await ledger.MoveAsync(SystemAccounts.ExternalInflowId, collection, 600_000_00, "payin:1", LedgerTransactionType.PayIn, _user, "Salary");
        await ledger.MoveAsync(collection, savings.Id, 200_000_00, "split:1", LedgerTransactionType.SavingsAllocation, _user, "Save");
        await db.SaveChangesAsync();

        Assert.Equal(400_000_00, (await db.LedgerAccounts.FindAsync(collection))!.Balance);
        Assert.Equal(200_000_00, savings.Balance);

        var audit = await ledger.AuditAsync();
        Assert.True(audit.IsHealthy, $"Total {audit.TotalOfAllBalances}, mismatches {audit.Mismatches.Count}");
    }

    [Fact]
    public async Task User_accounts_can_never_go_negative()
    {
        await using var db = NewDb();
        var ledger = new LedgerService(db, TimeProvider.System);
        var collection = await CollectionId(db, _user);
        var inTransit = (await db.LedgerAccounts.SingleAsync(a => a.UserId == _user && a.Type == LedgerAccountType.InTransit)).Id;

        var ex = await Assert.ThrowsAsync<AppException>(() =>
            ledger.MoveAsync(collection, inTransit, 1, "hold:x", LedgerTransactionType.TransferHold, _user, "Too much"));
        Assert.Equal("insufficient_funds", ex.Code);
        Assert.Equal(0, (await db.LedgerAccounts.FindAsync(collection))!.Balance); // nothing changed
    }

    [Fact]
    public async Task The_same_reference_can_only_be_posted_once()
    {
        await using var db = NewDb();
        var ledger = new LedgerService(db, TimeProvider.System);
        var collection = await CollectionId(db, _user);

        await ledger.MoveAsync(SystemAccounts.ExternalInflowId, collection, 1_000, "payin:dup", LedgerTransactionType.PayIn, _user, "a");
        await db.SaveChangesAsync();

        await Assert.ThrowsAsync<DuplicatePostingException>(() =>
            ledger.MoveAsync(SystemAccounts.ExternalInflowId, collection, 1_000, "payin:dup", LedgerTransactionType.PayIn, _user, "a"));
    }

    [Fact]
    public async Task Two_writers_on_one_balance_cannot_both_win()
    {
        await using (var seed = NewDb())
        {
            var l = new LedgerService(seed, TimeProvider.System);
            await l.MoveAsync(SystemAccounts.ExternalInflowId, await CollectionId(seed, _user), 10_000, "payin:c", LedgerTransactionType.PayIn, _user, "a");
            await seed.SaveChangesAsync();
        }

        await using var db1 = NewDb();
        await using var db2 = NewDb();
        var l1 = new LedgerService(db1, TimeProvider.System);
        var l2 = new LedgerService(db2, TimeProvider.System);
        var s1 = l1.CreateAccount(_user, LedgerAccountType.Savings, "s1");
        var s2 = l2.CreateAccount(_user, LedgerAccountType.Savings, "s2");

        // Both read balance 10,000 and both try to take 8,000.
        await l1.MoveAsync(await CollectionId(db1, _user), s1.Id, 8_000, "w:1", LedgerTransactionType.SavingsAllocation, _user, "1");
        await l2.MoveAsync(await CollectionId(db2, _user), s2.Id, 8_000, "w:2", LedgerTransactionType.SavingsAllocation, _user, "2");

        await db1.SaveChangesAsync();
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => db2.SaveChangesAsync());
    }

    [Fact]
    public async Task A_pay_in_can_only_be_split_once()
    {
        var payIn = Guid.NewGuid();
        var key = SplitService.PayInRunKey(payIn);
        await using var db = NewDb();
        db.SplitRuns.Add(new SplitRun { Id = Guid.NewGuid(), UserId = _user, RunKey = key, PayInId = payIn, CycleKey = "2026-12", CreatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();

        // Same pay-in again, e.g. the webhook and the scheduler racing.
        db.SplitRuns.Add(new SplitRun { Id = Guid.NewGuid(), UserId = _user, RunKey = key, PayInId = payIn, CycleKey = "2026-12", CreatedAt = DateTime.UtcNow });
        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.True(SplitService.IsUniqueViolation(ex));
    }

    public void Dispose() => _conn.Dispose();
}

public class PayCycleTests
{
    [Fact]
    public void Cycle_key_uses_nigerian_time()
    {
        // 23:30 UTC on 30 Nov is 00:30 on 1 Dec in Lagos (UTC+1).
        Assert.Equal("2026-12", PayCycle.KeyFor(new DateTime(2026, 11, 30, 23, 30, 0, DateTimeKind.Utc)));
        Assert.Equal("2026-11", PayCycle.KeyFor(new DateTime(2026, 11, 30, 22, 30, 0, DateTimeKind.Utc)));
    }

    [Fact]
    public void Next_pay_date_rolls_to_next_month_after_pay_day()
    {
        Assert.Equal(new DateOnly(2026, 12, 25), PayCycle.NextPayDate(25, new DateTime(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc)));
        Assert.Equal(new DateOnly(2027, 1, 25), PayCycle.NextPayDate(25, new DateTime(2026, 12, 26, 12, 0, 0, DateTimeKind.Utc)));
        Assert.Equal("2027-01", PayCycle.NextKey("2026-12"));
    }

    [Fact]
    public void Money_format_is_exact()
    {
        Assert.Equal(150_050, MoneyFormat.ToKobo(1500.50m));
        Assert.Throws<ArgumentException>(() => MoneyFormat.ToKobo(1.005m));
        Assert.Equal("₦600,000.00", MoneyFormat.Naira(600_000_00));
    }
}
