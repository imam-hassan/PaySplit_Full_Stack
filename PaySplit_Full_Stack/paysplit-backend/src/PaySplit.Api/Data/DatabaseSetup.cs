using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace PaySplit.Api.Data;

/// <summary>Postgres helpers: accept the connection string in any common form, and create our tables once.</summary>
public static class DatabaseSetup
{
    /// <summary>
    /// Accepts "postgresql://user:pass@host:5432/db" (what Supabase/Neon show) or "Host=...;Username=..." and
    /// returns an Npgsql connection string with SSL on and a small pool (Supabase's pooler allows few connections).
    /// Returns null when nothing is set, so the app falls back to SQLite.
    /// </summary>
    public static string? NormalizePostgres(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        raw = raw.Trim();
        NpgsqlConnectionStringBuilder b;
        if (raw.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase) || raw.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase))
        {
            var uri = new Uri(raw);
            var userInfo = uri.UserInfo.Split(':', 2);
            b = new NpgsqlConnectionStringBuilder
            {
                Host = uri.Host,
                Port = uri.Port > 0 ? uri.Port : 5432,
                Database = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/')) is { Length: > 0 } dbName ? dbName : "postgres",
                Username = Uri.UnescapeDataString(userInfo[0]),
                Password = userInfo.Length > 1 ? Uri.UnescapeDataString(userInfo[1]) : null,
            };
        }
        else
        {
            b = new NpgsqlConnectionStringBuilder(raw);
        }

        if (b.SslMode is SslMode.Disable or SslMode.Allow or SslMode.Prefer) b.SslMode = SslMode.Require;
        if (b.MaxPoolSize > 10) b.MaxPoolSize = 10;
        if (b.KeepAlive == 0) b.KeepAlive = 30;
        b.CommandTimeout = Math.Max(b.CommandTimeout, 30);
        return b.ConnectionString;
    }

    /// <summary>
    /// Creates PaySplit's tables on an empty Postgres database. EnsureCreated() can't be used on Supabase:
    /// it sees Supabase's own tables (auth, storage) and wrongly thinks the database is already set up.
    /// </summary>
    public static async Task CreatePostgresTablesAsync(AppDbContext db, ILogger logger)
    {
        var conn = db.Database.GetDbConnection();
        await conn.OpenAsync();
        try
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT to_regclass('\"AspNetUsers\"') IS NOT NULL";
            var exists = (bool)(await cmd.ExecuteScalarAsync() ?? false);
            if (exists) return;
        }
        finally
        {
            await conn.CloseAsync();
        }

        logger.LogWarning("Creating PaySplit tables in Postgres (first run).");
        await db.GetService<IRelationalDatabaseCreator>().CreateTablesAsync();
    }
}
