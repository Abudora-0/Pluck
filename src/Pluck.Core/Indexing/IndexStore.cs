using Microsoft.Data.Sqlite;
using Pluck.Core.History;

namespace Pluck.Core.Indexing;

/// <summary>SQLite persistence for the file index, pick history and pinned folders.</summary>
public sealed class IndexStore : IDisposable
{
    private readonly Lock _gate = new();
    private readonly SqliteConnection _db;

    public IndexStore(string databasePath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(databasePath))!);
        var connection = new SqliteConnectionStringBuilder { DataSource = databasePath, Pooling = false };
        _db = new SqliteConnection(connection.ToString());
        _db.Open();
        Execute("""
            PRAGMA journal_mode = WAL;
            PRAGMA synchronous = NORMAL;
            CREATE TABLE IF NOT EXISTS files(
                path TEXT PRIMARY KEY COLLATE NOCASE,
                root TEXT NOT NULL COLLATE NOCASE,
                is_dir INTEGER NOT NULL,
                size INTEGER NOT NULL,
                modified INTEGER NOT NULL) WITHOUT ROWID;
            CREATE INDEX IF NOT EXISTS files_root ON files(root);
            CREATE TABLE IF NOT EXISTS picks(
                path TEXT NOT NULL COLLATE NOCASE,
                app TEXT NOT NULL COLLATE NOCASE,
                action INTEGER NOT NULL,
                count INTEGER NOT NULL,
                last_used INTEGER NOT NULL,
                PRIMARY KEY(path, app, action)) WITHOUT ROWID;
            CREATE TABLE IF NOT EXISTS pins(path TEXT PRIMARY KEY COLLATE NOCASE) WITHOUT ROWID;
            """);
    }

    public List<IndexEntry> LoadEntries()
    {
        lock (_gate)
        {
            using var command = _db.CreateCommand();
            command.CommandText = "SELECT path, root, is_dir, size, modified FROM files";
            using var reader = command.ExecuteReader();
            var result = new List<IndexEntry>();
            var roots = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            while (reader.Read())
            {
                var root = reader.GetString(1);
                if (!roots.TryGetValue(root, out var shared)) roots[root] = shared = root;
                result.Add(new IndexEntry(reader.GetString(0), shared, reader.GetBoolean(2),
                    reader.GetInt64(3), new DateTime(reader.GetInt64(4), DateTimeKind.Utc)));
            }
            return result;
        }
    }

    public void ReplaceRoot(string root, IReadOnlyCollection<IndexEntry> entries)
    {
        lock (_gate)
        {
            using var transaction = _db.BeginTransaction();
            Execute("DELETE FROM files WHERE root = $root", transaction, ("$root", root));
            Insert(entries, transaction);
            transaction.Commit();
        }
    }

    public void Apply(IReadOnlyCollection<string> removedTrees, IReadOnlyCollection<IndexEntry> upserts)
    {
        lock (_gate)
        {
            using var transaction = _db.BeginTransaction();
            foreach (var path in removedTrees)
            {
                // ']' is the character after '\', so this range covers everything below the folder.
                Execute("DELETE FROM files WHERE path = $path OR (path >= $low AND path < $high)", transaction,
                    ("$path", path), ("$low", path + "\\"), ("$high", path + "]"));
            }
            Insert(upserts, transaction);
            transaction.Commit();
        }
    }

    public void RemoveRoot(string root)
    {
        lock (_gate) Execute("DELETE FROM files WHERE root = $root", null, ("$root", root));
    }

    public List<PickRecord> LoadPicks()
    {
        lock (_gate)
        {
            using var command = _db.CreateCommand();
            command.CommandText = "SELECT path, app, action, count, last_used FROM picks";
            using var reader = command.ExecuteReader();
            var result = new List<PickRecord>();
            while (reader.Read())
            {
                result.Add(new PickRecord(reader.GetString(0), reader.GetString(1), (PickAction)reader.GetInt32(2),
                    reader.GetInt32(3), new DateTime(reader.GetInt64(4), DateTimeKind.Utc)));
            }
            return result;
        }
    }

    public void SavePick(PickRecord pick)
    {
        lock (_gate)
        {
            Execute("""
                INSERT INTO picks(path, app, action, count, last_used) VALUES($path, $app, $action, $count, $last)
                ON CONFLICT(path, app, action) DO UPDATE SET count = $count, last_used = $last
                """, null,
                ("$path", pick.Path), ("$app", pick.App), ("$action", (int)pick.Action),
                ("$count", pick.Count), ("$last", pick.LastUsedUtc.Ticks));
        }
    }

    public List<string> LoadPins()
    {
        lock (_gate)
        {
            using var command = _db.CreateCommand();
            command.CommandText = "SELECT path FROM pins";
            using var reader = command.ExecuteReader();
            var result = new List<string>();
            while (reader.Read()) result.Add(reader.GetString(0));
            return result;
        }
    }

    public void SetPin(string path, bool pinned)
    {
        lock (_gate)
        {
            var sql = pinned ? "INSERT OR IGNORE INTO pins(path) VALUES($path)" : "DELETE FROM pins WHERE path = $path";
            Execute(sql, null, ("$path", path));
        }
    }

    public void Dispose() => _db.Dispose();

    private void Insert(IReadOnlyCollection<IndexEntry> entries, SqliteTransaction transaction)
    {
        if (entries.Count == 0) return;
        using var command = _db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            "INSERT OR REPLACE INTO files(path, root, is_dir, size, modified) VALUES($path, $root, $dir, $size, $modified)";
        var path = command.Parameters.Add("$path", SqliteType.Text);
        var root = command.Parameters.Add("$root", SqliteType.Text);
        var dir = command.Parameters.Add("$dir", SqliteType.Integer);
        var size = command.Parameters.Add("$size", SqliteType.Integer);
        var modified = command.Parameters.Add("$modified", SqliteType.Integer);
        foreach (var entry in entries)
        {
            path.Value = entry.Path;
            root.Value = entry.Root;
            dir.Value = entry.IsDirectory ? 1 : 0;
            size.Value = entry.Size;
            modified.Value = entry.ModifiedUtc.Ticks;
            command.ExecuteNonQuery();
        }
    }

    private void Execute(string sql, SqliteTransaction? transaction = null, params (string Name, object Value)[] values)
    {
        using var command = _db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach (var (name, value) in values) command.Parameters.AddWithValue(name, value);
        command.ExecuteNonQuery();
    }
}
