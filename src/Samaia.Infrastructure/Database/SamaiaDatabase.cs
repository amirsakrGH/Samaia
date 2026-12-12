using Microsoft.Data.Sqlite;

namespace Samaia.Infrastructure.Database;

/// <summary>
/// SQLite store under %LocalAppData%\Samaia. Policy: WAL journal (readers never block the writer),
/// one short-lived pooled connection per operation, all calls off the UI/audio threads,
/// versioned migrations via PRAGMA user_version with a backup copy taken before upgrading an existing database.
/// A corrupt database is moved aside (never deleted) and a fresh one is created.
/// </summary>
public sealed class SamaiaDatabase
{
    readonly string _connectionString;

    public string FilePath { get; }
    /// <summary>Set when startup found a corrupt database and moved it aside to this path.</summary>
    public string? QuarantinedPath { get; private set; }
    public int SchemaVersion { get; private set; }

    public SamaiaDatabase(string filePath)
    {
        FilePath = filePath;
        _connectionString = new SqliteConnectionStringBuilder { DataSource = filePath, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = true, DefaultTimeout = 10 }.ToString();
    }

    public static string DefaultPath() => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Samaia", "samaia.db");

    /// <summary>Opens (creating, recovering and migrating as needed). Call once at startup, off the UI thread.</summary>
    public void Initialize()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        if (File.Exists(FilePath) && !IsHealthy()) Quarantine();
        using var c = Open();
        Exec(c, "PRAGMA journal_mode=WAL;");
        Migrate(c);
    }

    public SqliteConnection Open()
    {
        var c = new SqliteConnection(_connectionString);
        c.Open();
        c.CreateFunction("samaia_norm", (string? text) => Samaia.Core.Library.SearchText.Normalize(text), isDeterministic: true);
        Exec(c, "PRAGMA foreign_keys=ON; PRAGMA busy_timeout=5000; PRAGMA synchronous=NORMAL;");
        return c;
    }

    bool IsHealthy()
    {
        try
        {
            using var c = new SqliteConnection(_connectionString);
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "PRAGMA quick_check;";
            return cmd.ExecuteScalar() as string == "ok";
        }
        catch (SqliteException) { return false; }
    }

    void Quarantine()
    {
        SqliteConnection.ClearAllPools();
        string stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss");
        string target = Path.Combine(Path.GetDirectoryName(FilePath)!, $"samaia.corrupt-{stamp}.db");
        File.Move(FilePath, target);
        foreach (var suffix in new[] { "-wal", "-shm" })
            if (File.Exists(FilePath + suffix)) File.Move(FilePath + suffix, target + suffix);
        QuarantinedPath = target;
    }

    void Migrate(SqliteConnection c)
    {
        int version = Convert.ToInt32(Scalar(c, "PRAGMA user_version;"));
        if (version > Migrations.All.Count)
            throw new InvalidOperationException($"Database schema v{version} is newer than this Samaia build supports (v{Migrations.All.Count}).");
        if (version > 0 && version < Migrations.All.Count)
        {
            // Safety copy before changing an existing user database.
            string backup = $"{FilePath}.bak-v{version}";
            using var dest = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = backup }.ToString());
            dest.Open();
            c.BackupDatabase(dest);
        }
        for (int v = version; v < Migrations.All.Count; v++)
        {
            using var tx = c.BeginTransaction();
            using (var cmd = c.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = Migrations.All[v] + $"\nPRAGMA user_version = {v + 1};";
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
        SchemaVersion = Migrations.All.Count;
    }

    static void Exec(SqliteConnection c, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    static object? Scalar(SqliteConnection c, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        return cmd.ExecuteScalar();
    }
}
