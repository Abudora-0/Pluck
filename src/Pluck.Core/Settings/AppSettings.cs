using System.Text.Json;

namespace Pluck.Core.Settings;

public sealed class AppSettings
{
    public List<string> Folders { get; set; } = [];
    public string Hotkey { get; set; } = "Ctrl+Space";
    public string TransferHotkey { get; set; } = "Ctrl+Alt+M";
    public string LaunchHotkey { get; set; } = "Ctrl+Alt+O";
    public bool ExplorerMenu { get; set; }
    public string Theme { get; set; } = "mono";
    public List<string> ExcludedApps { get; set; } = [];
    public bool StartWithWindows { get; set; }
    public bool AutoUpdate { get; set; } = true;

    // What the updater remembers: the version that last ran, the one it last tried to install, and the one
    // it last mentioned.
    public string LastVersion { get; set; } = "";
    public string UpdateTried { get; set; } = "";
    public string UpdateSeen { get; set; } = "";

    public bool IsExcluded(string processName) =>
        ExcludedApps.Contains(processName, StringComparer.OrdinalIgnoreCase);
}

public sealed class SettingsStore(string path)
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public bool Exists => File.Exists(path);

    public AppSettings Load(Func<AppSettings> defaults)
    {
        if (!Exists) return defaults();
        try
        {
            return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Options) ?? defaults();
        }
        catch (JsonException)
        {
            // Keep the broken file around rather than silently overwriting someone's edits.
            File.Copy(path, path + ".broken", overwrite: true);
            return defaults();
        }
    }

    public void Save(AppSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temporary = path + ".new";
        File.WriteAllText(temporary, JsonSerializer.Serialize(settings, Options));
        File.Move(temporary, path, overwrite: true);
    }
}
