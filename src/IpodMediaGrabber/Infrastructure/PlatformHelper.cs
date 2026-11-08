using System.Diagnostics;

namespace IpodMediaGrabber.Infrastructure;

public static class PlatformHelper
{
    public static string ExeName(string baseName) => OperatingSystem.IsWindows() ? baseName + ".exe" : baseName;

    /// <summary>Opens a folder in Explorer/Finder/file manager, or an http(s) URL in the default browser.</summary>
    public static void Open(string pathOrUrl)
    {
        // Only ever hand the shell an http/https URL or a path that actually exists — never an arbitrary string.
        var isWebUrl = Uri.TryCreate(pathOrUrl, UriKind.Absolute, out var u)
                       && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps);
        if (!isWebUrl && !File.Exists(pathOrUrl) && !Directory.Exists(pathOrUrl))
        {
            AppLog.Write($"[AVISO] Ignorado pedido para abrir um destino inválido.");
            return;
        }

        try
        {
            if (OperatingSystem.IsWindows())
                Process.Start(new ProcessStartInfo(pathOrUrl) { UseShellExecute = true });
            else if (OperatingSystem.IsMacOS())
                Process.Start(new ProcessStartInfo("open") { ArgumentList = { pathOrUrl }, UseShellExecute = false });
            else
                Process.Start(new ProcessStartInfo("xdg-open") { ArgumentList = { pathOrUrl }, UseShellExecute = false });
        }
        catch (Exception ex)
        {
            AppLog.Write($"[AVISO] Não foi possível abrir '{pathOrUrl}': {ex.Message}");
        }
    }

    public static void MakeExecutable(string path)
    {
        if (OperatingSystem.IsWindows())
            return;
        File.SetUnixFileMode(path,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
            UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
            UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
    }

    /// <summary>
    /// Restricts a file to the owner only (0600) on macOS/Linux. No-op on Windows, where DPAPI already binds the
    /// encrypted token file to the user and data lives under the per-user profile. Best-effort; never throws.
    /// </summary>
    public static void RestrictToUser(string path)
    {
        if (OperatingSystem.IsWindows())
            return;
        try
        {
            if (File.Exists(path))
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        catch
        {
            // permissions are a hardening nicety, not a hard requirement
        }
    }

    public static string? FindOnPath(string baseName)
    {
        var name = ExeName(baseName);
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(dir.Trim('"'), name);
                if (File.Exists(candidate))
                    return candidate;
            }
            catch { /* malformed PATH entry */ }
        }
        // Common Homebrew locations are not on PATH for GUI apps launched from Finder.
        if (OperatingSystem.IsMacOS())
            foreach (var dir in new[] { "/opt/homebrew/bin", "/usr/local/bin" })
                if (File.Exists(Path.Combine(dir, name)))
                    return Path.Combine(dir, name);
        return null;
    }

    /// <summary>Makes a string safe as a file/folder name on Windows, macOS, Linux and FAT-formatted iPods.</summary>
    public static string SafeFileName(string? name, string fallback = "Sem título")
    {
        if (string.IsNullOrWhiteSpace(name))
            return fallback;
        var invalid = new HashSet<char>(Path.GetInvalidFileNameChars()) { '<', '>', ':', '"', '/', '\\', '|', '?', '*' };
        var chars = name.Select(c => invalid.Contains(c) || char.IsControl(c) ? '_' : c).ToArray();
        var s = new string(chars).Trim().TrimEnd('.', ' ');
        if (s.Length > 120)
            s = s[..120].TrimEnd('.', ' ');
        if (string.IsNullOrWhiteSpace(s))
            return fallback;
        // Windows reserved device names (CON, PRN, AUX, NUL, COM1-9, LPT1-9) can't be used even with an extension.
        var stem = s.Split('.', 2)[0].ToUpperInvariant();
        if (ReservedNames.Contains(stem))
            s = "_" + s;
        return s;
    }

    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    /// <summary>
    /// Creates a directory, mapping a permission/ransomware-protection failure to a clear, actionable message.
    /// On Windows, Controlled Folder Access surfaces as UnauthorizedAccessException or a WinError-2
    /// FileNotFoundException when creating a subfolder — both are handled here.
    /// </summary>
    public static void EnsureDirectory(string dir)
    {
        try
        {
            Directory.CreateDirectory(dir);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            throw new UserFacingException(DescribeWriteFailure(dir, ex), ex);
        }
    }

    public static string DescribeWriteFailure(string path, Exception ex)
    {
        if (OperatingSystem.IsWindows())
            return $"Não foi possível gravar em \"{path}\". No Windows isso quase sempre é o Acesso Controlado a Pastas " +
                   "(proteção contra ransomware) bloqueando o app. Libere o ipod-media-grabber (e o yt-dlp/ffmpeg da pasta de dados) " +
                   "em Segurança do Windows → Proteção contra vírus e ameaças → Proteção contra ransomware → Permitir um aplicativo, " +
                   "ou escolha uma pasta de saída fora de Documentos / Imagens / Músicas / Vídeos / Área de Trabalho. " +
                   $"Detalhe: {ex.Message}";
        return $"Não foi possível gravar em \"{path}\": {ex.Message}. Verifique as permissões ou escolha outra pasta de saída.";
    }

    public static string FormatBytes(long bytes)
        => bytes >= 1 << 30 ? $"{bytes / (double)(1 << 30):0.00} GB"
         : bytes >= 1 << 20 ? $"{bytes / (double)(1 << 20):0.0} MB"
         : $"{bytes / 1024.0:0} KB";
}
