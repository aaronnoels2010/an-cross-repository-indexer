using System.Globalization;
using System.Text.Json;
using DepIndex.Core.Linking;
using DepIndex.Core.Model;
using DepIndex.Core.Parsing;
using DepIndex.Core.Serialization;
using DepIndex.Core.Storage;
using Microsoft.Data.Sqlite;

namespace DepIndex.Storage.Sqlite;

/// <summary>
/// <see cref="IIndexStore"/> on one SQLite file. WAL mode lets readers work during a scan; writes are serialized.
/// Parse results and edge attributes are stored as JSON, so new modules need no schema change.
/// </summary>
public sealed class SqliteIndexStore(string databasePath) : IIndexStore
{
    private const string Parsed = nameof(FileStatus.Parsed);
    private const string Stale = nameof(FileStatus.Stale);

    private const string Schema = """
        PRAGMA journal_mode = WAL;
        PRAGMA synchronous = NORMAL;
        CREATE TABLE IF NOT EXISTS repos (
            id TEXT PRIMARY KEY, source TEXT NOT NULL, name TEXT NOT NULL, web_url TEXT,
            last_commit TEXT, last_scan_at TEXT, status TEXT NOT NULL, error TEXT);
        CREATE TABLE IF NOT EXISTS files (
            repo TEXT NOT NULL, path TEXT NOT NULL, blob_sha TEXT NOT NULL, commit_sha TEXT NOT NULL,
            parse_key TEXT NOT NULL, status TEXT NOT NULL, message TEXT, encoding TEXT, result_json TEXT,
            PRIMARY KEY (repo, path));
        CREATE INDEX IF NOT EXISTS ix_files_parse_key_status ON files (parse_key, status);
        CREATE TABLE IF NOT EXISTS nodes (
            id TEXT PRIMARY KEY, kind TEXT NOT NULL, name TEXT NOT NULL, repo TEXT, path TEXT, resolved INTEGER NOT NULL);
        CREATE INDEX IF NOT EXISTS ix_nodes_kind_name ON nodes (kind, name COLLATE NOCASE);
        CREATE TABLE IF NOT EXISTS edges (
            from_id TEXT NOT NULL, to_id TEXT NOT NULL, kind TEXT NOT NULL, repo TEXT NOT NULL, path TEXT NOT NULL,
            line INTEGER NOT NULL, commit_sha TEXT NOT NULL, confidence INTEGER NOT NULL, stale INTEGER NOT NULL,
            attributes_json TEXT NOT NULL);
        CREATE INDEX IF NOT EXISTS ix_edges_to ON edges (to_id);
        CREATE INDEX IF NOT EXISTS ix_edges_from ON edges (from_id);
        CREATE INDEX IF NOT EXISTS ix_edges_repo ON edges (repo);
        """;

    private const string EdgeColumns = "from_id, to_id, kind, repo, path, line, commit_sha, confidence, stale, attributes_json";

    private const string FileColumns = "repo, path, blob_sha, commit_sha, parse_key, status, message, encoding";

    private readonly string _connectionString = new SqliteConnectionStringBuilder
    {
        DataSource = databasePath,
        Pooling = true,
        DefaultTimeout = 60,
    }.ToString();

    private readonly SemaphoreSlim _writeLock = new(1, 1);

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = Command(connection, null, Schema);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<RepoState>> GetReposAsync(string? source = null, CancellationToken cancellationToken = default) =>
        await QueryAsync("SELECT * FROM repos WHERE $source IS NULL OR source = $source ORDER BY id", ReadRepo, cancellationToken,
            ("$source", source));

    public async Task<RepoState?> GetRepoAsync(string id, CancellationToken cancellationToken = default) =>
        (await QueryAsync("SELECT * FROM repos WHERE id = $id", ReadRepo, cancellationToken, ("$id", id))).FirstOrDefault();

    public Task SaveRepoAsync(RepoState state, CancellationToken cancellationToken = default) =>
        WriteAsync(async (connection, transaction) =>
        {
            await using var command = Command(connection, transaction, """
                INSERT INTO repos (id, source, name, web_url, last_commit, last_scan_at, status, error)
                VALUES ($id, $source, $name, $web_url, $last_commit, $last_scan_at, $status, $error)
                ON CONFLICT (id) DO UPDATE SET source = excluded.source, name = excluded.name, web_url = excluded.web_url,
                    last_commit = excluded.last_commit, last_scan_at = excluded.last_scan_at, status = excluded.status, error = excluded.error
                """, "$id", "$source", "$name", "$web_url", "$last_commit", "$last_scan_at", "$status", "$error");
            await ExecuteAsync(command, cancellationToken, state.Id, state.Source, state.Name, state.WebUrl, state.LastScannedCommit,
                state.LastScanAt?.ToString("O", CultureInfo.InvariantCulture), state.Status.ToString(), state.Error);
        }, cancellationToken);

    public Task DeleteRepoAsync(string id, CancellationToken cancellationToken = default) =>
        WriteAsync(async (connection, transaction) =>
        {
            await using var command = Command(connection, transaction, "DELETE FROM files WHERE repo = $id; DELETE FROM repos WHERE id = $id", "$id");
            await ExecuteAsync(command, cancellationToken, id);
        }, cancellationToken);

    public async Task<IReadOnlyList<FileRecord>> GetFilesAsync(string repo, CancellationToken cancellationToken = default) =>
        await QueryAsync($"SELECT {FileColumns}, result_json FROM files WHERE repo = $repo ORDER BY path", ReadFile, cancellationToken,
            ("$repo", repo));

    public async Task<IReadOnlyList<FileRecord>> GetUnparsedFilesAsync(string? repo = null, CancellationToken cancellationToken = default) =>
        await QueryAsync($"""
            SELECT {FileColumns}, NULL AS result_json FROM files
            WHERE status <> '{Parsed}' AND ($repo IS NULL OR repo = $repo) ORDER BY repo, path
            """, ReadFile, cancellationToken, ("$repo", repo));

    public async Task<ParseResult?> FindCachedParseAsync(string parseKey, CancellationToken cancellationToken = default) =>
        ToParseResult((await QueryAsync($"SELECT result_json FROM files WHERE parse_key = $key AND status = '{Parsed}' LIMIT 1",
            r => r.GetString(0), cancellationToken, ("$key", parseKey))).FirstOrDefault());

    public Task ApplyFileChangesAsync(string repo, IReadOnlyList<FileRecord> upserts, IReadOnlyList<string> deletedPaths,
        CancellationToken cancellationToken = default)
    {
        // Serialize before the write lock, so other repos can write meanwhile.
        var rows = upserts.Select(f => new object?[]
        {
            f.Repo, f.Path, f.BlobSha, f.Commit, f.ParseKey, f.Status.ToString(), f.Message, f.Encoding,
            f.Result is null ? null : JsonSerializer.Serialize(f.Result, IndexJson.Options),
        }).ToList();

        return WriteAsync(async (connection, transaction) =>
        {
            await using var delete = Command(connection, transaction, "DELETE FROM files WHERE repo = $repo AND path = $path", "$repo", "$path");
            foreach (var path in deletedPaths)
            {
                await ExecuteAsync(delete, cancellationToken, repo, path);
            }

            await using var upsert = Command(connection, transaction, $"""
                INSERT OR REPLACE INTO files ({FileColumns}, result_json)
                VALUES ($repo, $path, $blob, $commit, $key, $status, $message, $encoding, $result)
                """, "$repo", "$path", "$blob", "$commit", "$key", "$status", "$message", "$encoding", "$result");
            foreach (var row in rows)
            {
                await ExecuteAsync(upsert, cancellationToken, row);
            }
        }, cancellationToken);
    }

    public async Task<IReadOnlyList<FileParse>> GetAllParsesAsync(CancellationToken cancellationToken = default) =>
        await QueryAsync($"""
            SELECT repo, path, commit_sha, status, result_json FROM files
            WHERE status IN ('{Parsed}', '{Stale}') AND result_json IS NOT NULL ORDER BY repo, path
            """,
            r => new FileParse(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3) == Stale, ToParseResult(r.GetString(4))!),
            cancellationToken);

    public Task ReplaceGraphAsync(LinkedGraph graph, CancellationToken cancellationToken = default) =>
        WriteAsync(async (connection, transaction) =>
        {
            await using (var clear = Command(connection, transaction, "DELETE FROM edges; DELETE FROM nodes;"))
            {
                await clear.ExecuteNonQueryAsync(cancellationToken);
            }

            await using var nodes = Command(connection, transaction,
                "INSERT INTO nodes (id, kind, name, repo, path, resolved) VALUES ($id, $kind, $name, $repo, $path, $resolved)",
                "$id", "$kind", "$name", "$repo", "$path", "$resolved");
            foreach (var node in graph.Nodes)
            {
                await ExecuteAsync(nodes, cancellationToken, node.Id, node.Kind.Value, node.Name, node.Repo, node.Path, node.Resolved ? 1 : 0);
            }

            await using var edges = Command(connection, transaction,
                $"INSERT INTO edges ({EdgeColumns}) VALUES ($from, $to, $kind, $repo, $path, $line, $commit, $confidence, $stale, $attributes)",
                "$from", "$to", "$kind", "$repo", "$path", "$line", "$commit", "$confidence", "$stale", "$attributes");
            foreach (var edge in graph.Edges)
            {
                await ExecuteAsync(edges, cancellationToken, edge.FromId, edge.ToId, edge.Kind.Value, edge.Evidence.Repo, edge.Evidence.Path,
                    edge.Evidence.Line, edge.Evidence.Commit, (int)edge.Confidence, edge.Stale ? 1 : 0,
                    JsonSerializer.Serialize(edge.Attributes, IndexJson.Options));
            }
        }, cancellationToken);

    public async Task<Node?> GetNodeAsync(string id, CancellationToken cancellationToken = default) =>
        (await QueryAsync("SELECT * FROM nodes WHERE id = $id", ReadNode, cancellationToken, ("$id", id))).FirstOrDefault();

    public async Task<IReadOnlyList<Node>> FindNodesAsync(NodeKind kind, string name, CancellationToken cancellationToken = default) =>
        await QueryAsync("SELECT * FROM nodes WHERE kind = $kind AND name = $name COLLATE NOCASE ORDER BY id", ReadNode, cancellationToken,
            ("$kind", kind.Value), ("$name", name));

    public async Task<IReadOnlyList<Node>> SearchNodesAsync(string text, NodeKind? kind = null, int limit = 50,
        CancellationToken cancellationToken = default) =>
        await QueryAsync("""
            SELECT * FROM nodes WHERE name LIKE '%' || $text || '%' ESCAPE '\' AND ($kind IS NULL OR kind = $kind)
            ORDER BY name, id LIMIT $limit
            """, ReadNode, cancellationToken,
            ("$text", EscapeLike(text)), ("$kind", kind?.Value), ("$limit", limit));

    public async Task<IReadOnlyList<Edge>> GetIncomingEdgesAsync(string nodeId, CancellationToken cancellationToken = default) =>
        await QueryAsync($"SELECT {EdgeColumns} FROM edges WHERE to_id = $id ORDER BY repo, path, line", ReadEdge, cancellationToken,
            ("$id", nodeId));

    public async Task<IReadOnlyList<Edge>> GetOutgoingEdgesAsync(string nodeId, CancellationToken cancellationToken = default) =>
        await QueryAsync($"SELECT {EdgeColumns} FROM edges WHERE from_id = $id ORDER BY repo, path, line", ReadEdge, cancellationToken,
            ("$id", nodeId));

    public async Task<IReadOnlyList<Edge>> GetWeakEdgesAsync(string? repo = null, int limit = 500, CancellationToken cancellationToken = default) =>
        await QueryAsync($"""
            SELECT {EdgeColumns} FROM edges
            WHERE (confidence >= $weak OR stale = 1) AND ($repo IS NULL OR repo = $repo)
            ORDER BY repo, path, line LIMIT $limit
            """, ReadEdge, cancellationToken,
            ("$weak", (int)Confidence.Ambiguous), ("$repo", repo), ("$limit", limit));

    private static ParseResult? ToParseResult(string? json) =>
        json is null ? null : JsonSerializer.Deserialize<ParseResult>(json, IndexJson.Options);

    private static RepoState ReadRepo(SqliteDataReader r) => new(
        r.GetString(r.GetOrdinal("id")), r.GetString(r.GetOrdinal("source")), r.GetString(r.GetOrdinal("name")),
        NullableString(r, "web_url"), NullableString(r, "last_commit"),
        NullableString(r, "last_scan_at") is { } at ? DateTimeOffset.Parse(at, CultureInfo.InvariantCulture) : null,
        Enum.Parse<RepoStatus>(r.GetString(r.GetOrdinal("status"))), NullableString(r, "error"));

    private static FileRecord ReadFile(SqliteDataReader r) => new(
        r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), Enum.Parse<FileStatus>(r.GetString(5)),
        NullableString(r, "message"), NullableString(r, "encoding"), ToParseResult(NullableString(r, "result_json")));

    private static Node ReadNode(SqliteDataReader r) => new(
        r.GetString(r.GetOrdinal("id")), new NodeKind(r.GetString(r.GetOrdinal("kind"))), r.GetString(r.GetOrdinal("name")),
        NullableString(r, "repo"), NullableString(r, "path"), r.GetInt32(r.GetOrdinal("resolved")) == 1);

    private static Edge ReadEdge(SqliteDataReader r) => new(
        r.GetString(0), r.GetString(1), new EdgeKind(r.GetString(2)),
        new Evidence(r.GetString(3), r.GetString(4), r.GetInt32(5), r.GetString(6)),
        (Confidence)r.GetInt32(7), r.GetInt32(8) == 1,
        JsonSerializer.Deserialize<Dictionary<string, string>>(r.GetString(9), IndexJson.Options) ?? []);

    private static string? NullableString(SqliteDataReader r, string column)
    {
        var ordinal = r.GetOrdinal(column);
        return r.IsDBNull(ordinal) ? null : r.GetString(ordinal);
    }

    private static string EscapeLike(string text) =>
        text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal);

    private async Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken)
    {
        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        return connection;
    }

    private async Task WriteAsync(Func<SqliteConnection, SqliteTransaction, Task> write, CancellationToken cancellationToken)
    {
        await _writeLock.WaitAsync(cancellationToken);
        try
        {
            await using var connection = await OpenAsync(cancellationToken);
            await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);
            await write(connection, transaction);
            await transaction.CommitAsync(cancellationToken);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private async Task<List<T>> QueryAsync<T>(string sql, Func<SqliteDataReader, T> read, CancellationToken cancellationToken,
        params (string Name, object? Value)[] parameters)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = Command(connection, null, sql, parameters.Select(p => p.Name).ToArray());
        SetValues(command, parameters.Select(p => p.Value).ToArray());
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var result = new List<T>();
        while (await reader.ReadAsync(cancellationToken))
        {
            result.Add(read(reader));
        }

        return result;
    }

    /// <summary>A command with its parameters created one time; loops only set the values.</summary>
    private static SqliteCommand Command(SqliteConnection connection, SqliteTransaction? transaction, string sql, params string[] parameterNames)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Transaction = transaction;
        foreach (var name in parameterNames)
        {
            command.Parameters.Add(new SqliteParameter { ParameterName = name });
        }

        return command;
    }

    private static Task ExecuteAsync(SqliteCommand command, CancellationToken cancellationToken, params object?[] values)
    {
        SetValues(command, values);
        return command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static void SetValues(SqliteCommand command, object?[] values)
    {
        for (var i = 0; i < values.Length; i++)
        {
            command.Parameters[i].Value = values[i] ?? DBNull.Value;
        }
    }
}
