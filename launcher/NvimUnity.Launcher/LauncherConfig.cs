using System.Text.Json;
using System.Text.Json.Serialization;

namespace NvimUnity.Launcher;

/// <summary>
/// Shared configuration, read from the same config.json the Unity package writes.
///
/// The old C++ launcher only ever read "last_project" and hardcoded both the nvim path
/// and the socket. Reading the full config here is what makes the Unity-side
/// "Neovim Path" preference actually take effect.
/// </summary>
internal sealed class LauncherConfig
{
    [JsonPropertyName("last_project")]
    public string LastProject { get; set; } = "";

    /// <summary>
    /// Custom nvim binary. Empty means auto-detect.
    /// </summary>
    [JsonPropertyName("neovim_path")]
    public string NeovimPath { get; set; } = "";

    /// <summary>
    /// Custom socket / pipe name. Empty means the platform default.
    /// </summary>
    [JsonPropertyName("socket")]
    public string Socket { get; set; } = "";

    private static readonly JsonSerializerOptions ReadOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>
    /// Config location. Mirrors ConfigManager.GetConfigPath() in the Unity package
    /// so both sides always agree on a single file.
    /// </summary>
    public static string GetConfigPath()
    {
        if (OperatingSystem.IsWindows())
        {
            string appData = Environment.GetFolderPath(
                Environment.SpecialFolder.ApplicationData);
            return Path.Combine(appData, "NvimUnity", "config.json");
        }

        if (OperatingSystem.IsMacOS())
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Path.Combine(home, "Library", "Application Support", "NvimUnity", "config.json");
        }

        // Linux / other Unix
        string xdg = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") ?? "";
        if (string.IsNullOrWhiteSpace(xdg))
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            xdg = Path.Combine(home, ".config");
        }

        return Path.Combine(xdg, "NvimUnity", "config.json");
    }

    /// <summary>
    /// Loads config.json. Never throws: a missing or corrupt file simply yields defaults,
    /// because failing to start the editor over a bad config file is worse than ignoring it.
    /// </summary>
    public static LauncherConfig Load()
    {
        try
        {
            string path = GetConfigPath();
            if (!File.Exists(path))
                return new LauncherConfig();

            string json = File.ReadAllText(path);
            if (string.IsNullOrWhiteSpace(json))
                return new LauncherConfig();

            return JsonSerializer.Deserialize<LauncherConfig>(json, ReadOptions)
                   ?? new LauncherConfig();
        }
        catch (Exception ex)
        {
            Warn($"Could not read config ({ex.Message}); falling back to defaults.");
            return new LauncherConfig();
        }
    }

    /// <summary>
    /// Writes a config file when none exists yet, so users can discover and edit it.
    /// </summary>
    public static void EnsureExists()
    {
        try
        {
            string path = GetConfigPath();
            if (File.Exists(path))
                return;

            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            var options = new JsonSerializerOptions { WriteIndented = true };
            File.WriteAllText(path, JsonSerializer.Serialize(new LauncherConfig(), options));
        }
        catch
        {
            // Read-only home or similar. Not fatal: we still work off defaults.
        }
    }

    internal static void Warn(string message)
    {
        if (Environment.GetEnvironmentVariable("NVIMUNITY_DEBUG") is { Length: > 0 })
            Console.Error.WriteLine($"[NvimUnity] {message}");
    }
}
