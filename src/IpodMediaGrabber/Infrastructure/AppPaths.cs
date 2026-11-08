namespace IpodMediaGrabber.Infrastructure;

/// <summary>Per-user data locations. Windows: %LOCALAPPDATA%, macOS: ~/Library/Application Support, Linux: ~/.local/share.</summary>
public static class AppPaths
{
    public const string AppName = "ipod-media-grabber";

    public static string DataDir { get; } = Ensure(Path.Combine(BaseDataDir(), AppName));
    public static string BinDir { get; } = Ensure(Path.Combine(DataDir, "bin"));
    public static string CacheDir { get; } = Ensure(Path.Combine(DataDir, "cache"));
    public static string LogDir { get; } = Ensure(Path.Combine(DataDir, "logs"));
    public static string ConfigFile { get; } = Path.Combine(DataDir, "config.json");
    public static string AudibleIdentityFile { get; } = Path.Combine(DataDir, "audible-identity.json");

    public static string DefaultOutputFolder
    {
        get
        {
            var music = Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);
            if (string.IsNullOrWhiteSpace(music))
                music = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Music");
            return Path.Combine(music, "iPod Media Grabber");
        }
    }

    private static string BaseDataDir()
    {
        var dir = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create);
        if (string.IsNullOrWhiteSpace(dir))
            dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
        return dir;
    }

    private static string Ensure(string dir)
    {
        Directory.CreateDirectory(dir);
        return dir;
    }
}
