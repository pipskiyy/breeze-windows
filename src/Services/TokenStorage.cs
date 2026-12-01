using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Breeze.Models;

namespace Breeze.Services;

public sealed class TokenStorage
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Breeze.Panasonic.ComfortCloud.v1");

    public string AppDataDir { get; }
    private string SessionFilePath => Path.Combine(AppDataDir, "session.dat");
    private string SettingsFilePath => Path.Combine(AppDataDir, "settings.json");
    private string SnapshotsFilePath => Path.Combine(AppDataDir, "snapshots.json");

    public TokenStorage()
    {
        var baseDir = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        AppDataDir = Path.Combine(baseDir, "Breeze");
        Directory.CreateDirectory(AppDataDir);
    }

    public SessionTokens LoadSession()
    {
        try
        {
            if (!File.Exists(SessionFilePath)) return new SessionTokens();
            var encrypted = File.ReadAllBytes(SessionFilePath);
            var decrypted = ProtectedData.Unprotect(encrypted, Entropy, DataProtectionScope.CurrentUser);
            var json = Encoding.UTF8.GetString(decrypted);
            return JsonSerializer.Deserialize<SessionTokens>(json, JsonOpts) ?? new SessionTokens();
        }
        catch
        {
            return new SessionTokens();
        }
    }

    public void SaveSession(SessionTokens tokens)
    {
        var json = JsonSerializer.Serialize(tokens, JsonOpts);
        var plain = Encoding.UTF8.GetBytes(json);
        var encrypted = ProtectedData.Protect(plain, Entropy, DataProtectionScope.CurrentUser);
        File.WriteAllBytes(SessionFilePath, encrypted);
    }

    public void ClearSession()
    {
        if (File.Exists(SessionFilePath))
        {
            File.Delete(SessionFilePath);
        }
    }

    public AppSettingsModel LoadSettings()
    {
        try
        {
            if (!File.Exists(SettingsFilePath)) return new AppSettingsModel();
            var json = File.ReadAllText(SettingsFilePath);
            var loaded = JsonSerializer.Deserialize<AppSettingsModel>(json, JsonOpts);
            if (loaded is null) return new AppSettingsModel();
            if (loaded.Presets is null || loaded.Presets.Count == 0)
            {
                loaded.Presets = AppSettingsModel.CreateDefaultPresets();
            }
            return loaded;
        }
        catch
        {
            return new AppSettingsModel();
        }
    }

    public void SaveSettings(AppSettingsModel settings)
    {
        var json = JsonSerializer.Serialize(settings, JsonOpts);
        File.WriteAllText(SettingsFilePath, json);
    }

    /// <summary>
    /// Keyed by "yyyy-MM-dd:HH" -> HourlyStatusSnapshot (Quiet/ECO recorded by Breeze per hour).
    /// </summary>
    public Dictionary<string, HourlyStatusSnapshot> LoadSnapshots()
    {
        try
        {
            if (!File.Exists(SnapshotsFilePath)) return new Dictionary<string, HourlyStatusSnapshot>();
            var json = File.ReadAllText(SnapshotsFilePath);
            return JsonSerializer.Deserialize<Dictionary<string, HourlyStatusSnapshot>>(json, JsonOpts)
                ?? new Dictionary<string, HourlyStatusSnapshot>();
        }
        catch
        {
            return new Dictionary<string, HourlyStatusSnapshot>();
        }
    }

    public void SaveSnapshots(Dictionary<string, HourlyStatusSnapshot> snapshots)
    {
        // Keep only the last 90 days of snapshots to stay lightweight.
        var cutoff = DateTimeOffset.Now.AddDays(-90);
        var pruned = snapshots
            .Where(kv => kv.Value.RecordedAt >= cutoff)
            .ToDictionary(kv => kv.Key, kv => kv.Value);
        var json = JsonSerializer.Serialize(pruned, JsonOpts);
        File.WriteAllText(SnapshotsFilePath, json);
    }
}
