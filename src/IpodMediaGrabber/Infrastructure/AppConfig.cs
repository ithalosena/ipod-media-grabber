using System.Text.Json;
using System.Text.Json.Serialization;

namespace IpodMediaGrabber.Infrastructure;

/// <summary>User preferences persisted to config.json in the app data folder.</summary>
public sealed class AppConfig
{
    public string OutputFolder { get; set; } = AppPaths.DefaultOutputFolder;
    public bool UseBrowserCookies { get; set; }
    public string CookieBrowser { get; set; } = "firefox";
    public string AudibleLocale { get; set; } = "us";
    public int SelectedTab { get; set; }
    public string Theme { get; set; } = "Dark"; // "Dark" (default) or "Light"

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    private static readonly object SaveLock = new();

    public static AppConfig Load()
    {
        try
        {
            if (File.Exists(AppPaths.ConfigFile))
            {
                var cfg = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(AppPaths.ConfigFile), JsonOptions);
                if (cfg is not null)
                {
                    if (string.IsNullOrWhiteSpace(cfg.OutputFolder))
                        cfg.OutputFolder = AppPaths.DefaultOutputFolder;
                    return cfg;
                }
            }
        }
        catch (Exception ex)
        {
            // Corrupt config: keep a copy for inspection and start with defaults.
            AppLog.WriteFile($"config.json inválido, usando padrões: {ex.Message}");
            try { File.Copy(AppPaths.ConfigFile, AppPaths.ConfigFile + ".bad", overwrite: true); } catch { /* best effort */ }
        }
        var fresh = new AppConfig();
        if (!File.Exists(AppPaths.ConfigFile))
            fresh.Save(); // first run: create config.json with defaults
        return fresh;
    }

    public void Save()
    {
        try
        {
            lock (SaveLock)
            {
                var tmp = AppPaths.ConfigFile + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(this, JsonOptions));
                File.Move(tmp, AppPaths.ConfigFile, overwrite: true);
                PlatformHelper.RestrictToUser(AppPaths.ConfigFile);
            }
        }
        catch (Exception ex)
        {
            AppLog.Write($"[AVISO] Não foi possível salvar config.json: {ex.Message}");
        }
    }
}
