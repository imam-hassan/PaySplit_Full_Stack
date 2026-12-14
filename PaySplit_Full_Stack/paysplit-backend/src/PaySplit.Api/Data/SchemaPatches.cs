using System.Data;
using Microsoft.EntityFrameworkCore;

namespace PaySplit.Api.Data;

/// <summary>
/// The app creates its SQLite database with EnsureCreated (no migrations yet), which never changes an
/// existing database. When a release adds a column, this adds it to databases made by older versions,
/// so nobody has to delete their test data. Safe to run on every start: it only adds what's missing.
/// Once EF migrations are introduced, migrations take over and this is no longer used.
/// </summary>
public static class SchemaPatches
{
    private static readonly (string Table, string Column, string Definition)[] Columns =
    [
        ("Beneficiaries", "Category", "TEXT NOT NULL DEFAULT 'Other'"),
        ("Beneficiaries", "Narration", "TEXT NULL"),
        ("SplitSettings", "EmployerName", "TEXT NULL"),
        ("AspNetUsers", "PasswordChangedAt", "TEXT NULL"),
        ("AspNetUsers", "AvatarUpdatedAt", "TEXT NULL"),
        ("AspNetUsers", "EmailSalaryAlerts", "INTEGER NOT NULL DEFAULT 1"),
        ("AspNetUsers", "EmailSplitAlerts", "INTEGER NOT NULL DEFAULT 1"),
        ("AspNetUsers", "EmailAccountAlerts", "INTEGER NOT NULL DEFAULT 1"),
    ];

    /// <summary>Whole tables added after the first release.</summary>
    private static readonly string[] Tables =
    [
        """
        CREATE TABLE IF NOT EXISTS "UserAvatars" (
            "UserId" TEXT NOT NULL CONSTRAINT "PK_UserAvatars" PRIMARY KEY,
            "ContentType" TEXT NOT NULL,
            "Data" BLOB NOT NULL,
            "UpdatedAt" TEXT NOT NULL,
            CONSTRAINT "FK_UserAvatars_AspNetUsers_UserId" FOREIGN KEY ("UserId") REFERENCES "AspNetUsers" ("Id") ON DELETE CASCADE
        );
        """,
    ];

    public static void Apply(AppDbContext db, ILogger logger)
    {
        if (!db.Database.IsSqlite()) return;
        var conn = db.Database.GetDbConnection();
        var wasOpen = conn.State == ConnectionState.Open;
        if (!wasOpen) conn.Open();
        try
        {
            foreach (var sql in Tables)
            {
                using var create = conn.CreateCommand();
                create.CommandText = sql;
                create.ExecuteNonQuery();
            }
            foreach (var (table, column, definition) in Columns)
            {
                if (HasColumn(conn, table, column)) continue;
                using var cmd = conn.CreateCommand();
                cmd.CommandText = $"ALTER TABLE \"{table}\" ADD COLUMN \"{column}\" {definition};";
                cmd.ExecuteNonQuery();
                logger.LogInformation("Database updated: added {Table}.{Column}", table, column);
            }
        }
        finally
        {
            if (!wasOpen) conn.Close();
        }
    }

    private static bool HasColumn(System.Data.Common.DbConnection conn, string table, string column)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"PRAGMA table_info(\"{table}\");";
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
            if (string.Equals(reader.GetString(1), column, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
}
