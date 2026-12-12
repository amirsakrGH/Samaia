using System.Text.Json;
using System.Text.Json.Serialization;
using Samaia.Core.Models;
using Samaia.Core.Persistence;
using Samaia.Infrastructure.Database;

namespace Samaia.Infrastructure.Persistence;

/// <summary>Settings as one JSON document (atomic save). Unknown or invalid JSON falls back to defaults.</summary>
public sealed class SqliteSettingsRepository(SamaiaDatabase db) : ISettingsRepository
{
    internal static readonly JsonSerializerOptions Json = new() { Converters = { new JsonStringEnumConverter() } };

    public Task<AppSettings> LoadAsync(CancellationToken ct = default) => Task.Run(() =>
    {
        using var c = db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT value FROM settings WHERE key = 'app'";
        if (cmd.ExecuteScalar() is not string json) return new AppSettings();
        try { return JsonSerializer.Deserialize<AppSettings>(json, Json) ?? new AppSettings(); }
        catch (JsonException) { return new AppSettings(); }
    }, ct);

    public Task SaveAsync(AppSettings settings, CancellationToken ct = default) => Task.Run(() =>
    {
        using var c = db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO settings(key, value) VALUES('app', $v) ON CONFLICT(key) DO UPDATE SET value = excluded.value";
        cmd.Parameters.AddWithValue("$v", JsonSerializer.Serialize(settings, Json));
        cmd.ExecuteNonQuery();
    }, ct);
}
