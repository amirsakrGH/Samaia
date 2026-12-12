using Microsoft.Data.Sqlite;
using Samaia.Core.Persistence;
using Samaia.Infrastructure.Database;

namespace Samaia.Infrastructure.Persistence;

public sealed class SqlitePlaybackRepository(SamaiaDatabase db) : IPlaybackRepository
{
    public Task<ResumePoint?> GetResumeAsync(string fileKey, CancellationToken ct = default) => Run(c =>
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT path, position_ms, duration_ms, updated_utc FROM resume_positions WHERE file_key = $k";
        cmd.Parameters.AddWithValue("$k", fileKey);
        using var r = cmd.ExecuteReader();
        return r.Read()
            ? new ResumePoint(fileKey, r.GetString(0), TimeSpan.FromMilliseconds(r.GetInt64(1)), TimeSpan.FromMilliseconds(r.GetInt64(2)), SqliteLibraryRepository.ParseUtc(r.GetString(3)))
            : null;
    }, ct);

    public Task SaveResumeAsync(ResumePoint p, CancellationToken ct = default) => Run(c =>
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            INSERT INTO resume_positions(file_key, path, position_ms, duration_ms, updated_utc) VALUES($k, $p, $pos, $dur, $t)
            ON CONFLICT(file_key) DO UPDATE SET path=excluded.path, position_ms=excluded.position_ms, duration_ms=excluded.duration_ms, updated_utc=excluded.updated_utc
            """;
        cmd.Parameters.AddWithValue("$k", p.FileKey);
        cmd.Parameters.AddWithValue("$p", p.Path);
        cmd.Parameters.AddWithValue("$pos", (long)p.Position.TotalMilliseconds);
        cmd.Parameters.AddWithValue("$dur", (long)p.Duration.TotalMilliseconds);
        cmd.Parameters.AddWithValue("$t", SqliteLibraryRepository.FormatUtc(p.UpdatedUtc));
        return cmd.ExecuteNonQuery();
    }, ct);

    public Task ClearResumeAsync(string fileKey, CancellationToken ct = default) => Run(c =>
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM resume_positions WHERE file_key = $k";
        cmd.Parameters.AddWithValue("$k", fileKey);
        return cmd.ExecuteNonQuery();
    }, ct);

    public Task SaveQueueAsync(IReadOnlyList<string> paths, int currentIndex, TimeSpan currentPosition, CancellationToken ct = default) => Run(c =>
    {
        using var tx = c.BeginTransaction();
        using (var del = c.CreateCommand()) { del.Transaction = tx; del.CommandText = "DELETE FROM queue_items"; del.ExecuteNonQuery(); }
        using (var ins = c.CreateCommand())
        {
            ins.Transaction = tx;
            ins.CommandText = "INSERT INTO queue_items(position, path) VALUES($i, $p)";
            var i = ins.Parameters.Add("$i", SqliteType.Integer);
            var p = ins.Parameters.Add("$p", SqliteType.Text);
            for (int k = 0; k < paths.Count; k++) { i.Value = k; p.Value = paths[k]; ins.ExecuteNonQuery(); }
        }
        using (var st = c.CreateCommand())
        {
            st.Transaction = tx;
            st.CommandText = "INSERT INTO settings(key, value) VALUES('queue.state', $v) ON CONFLICT(key) DO UPDATE SET value = excluded.value";
            st.Parameters.AddWithValue("$v", $"{currentIndex};{(long)currentPosition.TotalMilliseconds}");
            st.ExecuteNonQuery();
        }
        tx.Commit();
        return 0;
    }, ct);

    public Task<(IReadOnlyList<string> Paths, int CurrentIndex, TimeSpan Position)> LoadQueueAsync(CancellationToken ct = default) => Run(c =>
    {
        var paths = new List<string>();
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT path FROM queue_items ORDER BY position";
            using var r = cmd.ExecuteReader();
            while (r.Read()) paths.Add(r.GetString(0));
        }
        int index = -1;
        long ms = 0;
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT value FROM settings WHERE key = 'queue.state'";
            if (cmd.ExecuteScalar() is string v && v.Split(';') is [var a, var b] && int.TryParse(a, out var ai) && long.TryParse(b, out var bl))
            { index = ai; ms = bl; }
        }
        if (index >= paths.Count) index = paths.Count - 1;
        return ((IReadOnlyList<string>)paths, index, TimeSpan.FromMilliseconds(Math.Max(0, ms)));
    }, ct);

    Task<T> Run<T>(Func<SqliteConnection, T> work, CancellationToken ct) => Task.Run(() =>
    {
        using var c = db.Open();
        return work(c);
    }, ct);
}
