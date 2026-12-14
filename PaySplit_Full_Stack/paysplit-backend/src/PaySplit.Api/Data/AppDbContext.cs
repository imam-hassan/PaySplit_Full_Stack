using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using PaySplit.Api.Domain;

namespace PaySplit.Api.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options)
    : IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>(options), IDataProtectionKeyContext
{
    /// <summary>Encryption keys (tokens, PII). Used on Postgres so they survive restarts and redeploys.</summary>
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<KycVerification> KycVerifications => Set<KycVerification>();
    public DbSet<CollectionAccount> CollectionAccounts => Set<CollectionAccount>();
    public DbSet<LedgerAccount> LedgerAccounts => Set<LedgerAccount>();
    public DbSet<LedgerTransaction> LedgerTransactions => Set<LedgerTransaction>();
    public DbSet<LedgerEntry> LedgerEntries => Set<LedgerEntry>();
    public DbSet<SavingsWallet> SavingsWallets => Set<SavingsWallet>();
    public DbSet<Beneficiary> Beneficiaries => Set<Beneficiary>();
    public DbSet<SplitSettings> SplitSettings => Set<SplitSettings>();
    public DbSet<UserAvatar> UserAvatars => Set<UserAvatar>();
    public DbSet<SplitRule> SplitRules => Set<SplitRule>();
    public DbSet<PayIn> PayIns => Set<PayIn>();
    public DbSet<SplitRun> SplitRuns => Set<SplitRun>();
    public DbSet<SplitAllocation> SplitAllocations => Set<SplitAllocation>();
    public DbSet<Transfer> Transfers => Set<Transfer>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<EmailOutbox> EmailOutbox => Set<EmailOutbox>();
    public DbSet<WebhookEvent> WebhookEvents => Set<WebhookEvent>();
    public DbSet<AdminAuditLog> AdminAuditLogs => Set<AdminAuditLog>();

    protected override void ConfigureConventions(ModelConfigurationBuilder builder)
    {
        // Enums are stored as readable strings.
        builder.Properties<Enum>().HaveConversion<string>().HaveMaxLength(40);
        // Everything we store is UTC, so read it back as UTC (SQLite has no time zone at all).
        // (EF applies this to DateTime? properties too.)
        builder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
    }

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);

        b.Entity<AppUser>(e =>
        {
            e.Property(x => x.FirstName).HasMaxLength(80);
            e.Property(x => x.LastName).HasMaxLength(80);
            e.Property(x => x.LegalName).HasMaxLength(200);
            e.Property(x => x.FrozenReason).HasMaxLength(500);
            e.Ignore(x => x.FullName);
        });

        b.Entity<RefreshToken>(e =>
        {
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasIndex(x => new { x.UserId, x.FamilyId });
            e.Property(x => x.TokenHash).HasMaxLength(100);
            e.HasOne<AppUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<KycVerification>(e =>
        {
            e.HasIndex(x => x.UserId);
            e.HasIndex(x => x.IdNumberHash);
            e.HasOne<AppUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<CollectionAccount>(e =>
        {
            e.HasIndex(x => x.UserId).IsUnique();
            e.HasIndex(x => x.AccountReference).IsUnique();
            e.HasOne<AppUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<LedgerAccount>(e =>
        {
            e.HasIndex(x => new { x.UserId, x.Type });
            e.Property(x => x.Version).IsConcurrencyToken();
            e.Property(x => x.Currency).HasMaxLength(3);
        });

        b.Entity<LedgerTransaction>(e =>
        {
            e.HasIndex(x => x.Reference).IsUnique();
            e.HasIndex(x => x.DisplayReference);
            e.HasIndex(x => new { x.UserId, x.CreatedAt });
            e.HasIndex(x => x.TransferId);
            e.HasIndex(x => x.SplitRunId);
            e.Property(x => x.Reference).HasMaxLength(120);
            e.HasMany(x => x.Entries).WithOne(x => x.Transaction!).HasForeignKey(x => x.TransactionId);
        });

        b.Entity<LedgerEntry>(e =>
        {
            e.HasIndex(x => new { x.AccountId, x.CreatedAt });
            e.HasOne(x => x.Account).WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<SavingsWallet>(e =>
        {
            e.HasIndex(x => x.UserId);
            e.HasOne(x => x.LedgerAccount).WithMany().HasForeignKey(x => x.LedgerAccountId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Name).HasMaxLength(60);
            e.Property(x => x.Category).HasMaxLength(30);
            e.Property(x => x.AccentColor).HasMaxLength(20);
        });

        b.Entity<Beneficiary>(e =>
        {
            e.HasIndex(x => new { x.UserId, x.BankCode, x.AccountNumber });
            e.Property(x => x.Nickname).HasMaxLength(60);
            e.Property(x => x.AccountNumber).HasMaxLength(10);
            e.Property(x => x.Category).HasMaxLength(30);
            e.Property(x => x.Narration).HasMaxLength(100);
        });

        b.Entity<UserAvatar>(e =>
        {
            e.HasKey(x => x.UserId);
            e.Property(x => x.ContentType).HasMaxLength(40);
            e.HasOne<AppUser>().WithOne().HasForeignKey<UserAvatar>(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<SplitSettings>(e =>
        {
            e.HasKey(x => x.UserId);
            e.HasOne<AppUser>().WithOne().HasForeignKey<SplitSettings>(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<SplitRule>(e =>
        {
            e.HasIndex(x => new { x.UserId, x.Priority });
            e.Property(x => x.Name).HasMaxLength(60);
            e.Property(x => x.ConditionSenderName).HasMaxLength(120);
            e.HasOne(x => x.Beneficiary).WithMany().HasForeignKey(x => x.BeneficiaryId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.SavingsWallet).WithMany().HasForeignKey(x => x.SavingsWalletId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<PayIn>(e =>
        {
            e.HasIndex(x => x.ProviderReference).IsUnique();
            e.HasIndex(x => new { x.UserId, x.CycleKey });
        });

        b.Entity<SplitRun>(e =>
        {
            // The guarantee: a pay-in (or a manual request) is split once, never twice.
            e.HasIndex(x => new { x.UserId, x.RunKey }).IsUnique();
            e.HasIndex(x => x.PayInId).IsUnique();
            e.HasIndex(x => new { x.UserId, x.CycleKey });
            e.HasIndex(x => new { x.UserId, x.CreatedAt });
            e.Property(x => x.RunKey).HasMaxLength(100);
            e.HasMany(x => x.Allocations).WithOne(x => x.SplitRun!).HasForeignKey(x => x.SplitRunId);
        });

        b.Entity<Transfer>(e =>
        {
            e.HasIndex(x => x.Reference).IsUnique();
            e.HasIndex(x => x.ProviderReference).IsUnique();
            e.HasIndex(x => x.SplitAllocationId).IsUnique();
            e.HasIndex(x => new { x.Status, x.NextActionAt });
            e.HasIndex(x => new { x.UserId, x.CreatedAt });
            e.Property(x => x.Version).IsConcurrencyToken();
        });

        b.Entity<Notification>(e => e.HasIndex(x => new { x.UserId, x.IsRead, x.CreatedAt }));

        b.Entity<EmailOutbox>(e => e.HasIndex(x => new { x.Status, x.NextAttemptAt }));

        b.Entity<SplitAllocation>(e => e.HasIndex(x => x.RuleId));

        b.Entity<AdminAuditLog>(e => e.HasIndex(x => x.CreatedAt));

        b.Entity<WebhookEvent>(e =>
        {
            e.HasIndex(x => x.EventKey).IsUnique();
            e.HasIndex(x => new { x.ProcessedAt, x.ReceivedAt });
        });
    }
}

public class UtcDateTimeConverter() : ValueConverter<DateTime, DateTime>(
    v => v.Kind == DateTimeKind.Utc ? v : v.ToUniversalTime(),
    v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
