using System.IO.Compression;
using System.Runtime.InteropServices;
using IpodMediaGrabber.Infrastructure;
using IpodMediaGrabber.Jobs;

namespace IpodMediaGrabber.Tools;

public sealed record ToolSet(string YtDlp, string FfmpegDir, string? Deno);

/// <summary>
/// Locates yt-dlp, ffmpeg/ffprobe and (optionally) deno. On first use they are downloaded for the current
/// OS/architecture into the app data "bin" folder and reused afterwards. If the download fails, a copy found
/// on PATH is used; if there is none, a clear error with manual instructions is raised.
/// </summary>
public static class ToolManager
{
    private static readonly SemaphoreSlim Gate = new(1, 1);

    private enum Os { Windows, MacOS, Linux }

    private static Os CurrentOs =>
        OperatingSystem.IsWindows() ? Os.Windows :
        OperatingSystem.IsMacOS() ? Os.MacOS :
        OperatingSystem.IsLinux() ? Os.Linux :
        throw new UserFacingException("Sistema operacional não suportado (use Windows, macOS ou Linux).");

    private static bool IsArm64 => RuntimeInformation.OSArchitecture switch
    {
        Architecture.X64 => false,
        Architecture.Arm64 => true,
        var a => throw new UserFacingException($"Arquitetura {a} não suportada para download automático. {ManualHelp}"),
    };

    public static string YtDlpPath => Path.Combine(AppPaths.BinDir, PlatformHelper.ExeName("yt-dlp"));
    private static string FfmpegPath => Path.Combine(AppPaths.BinDir, PlatformHelper.ExeName("ffmpeg"));
    private static string FfprobePath => Path.Combine(AppPaths.BinDir, PlatformHelper.ExeName("ffprobe"));
    private static string DenoPath => Path.Combine(AppPaths.BinDir, PlatformHelper.ExeName("deno"));

    public static string ManualHelp =>
        "Instalação manual: baixe o yt-dlp em https://github.com/yt-dlp/yt-dlp/releases/latest e o ffmpeg + ffprobe " +
        "(Windows: https://github.com/yt-dlp/FFmpeg-Builds/releases • macOS/Linux: https://ffmpeg.martin-riedl.de) " +
        $"e coloque os executáveis em \"{AppPaths.BinDir}\" (ou instale-os no PATH do sistema). Depois tente de novo.";

    public static async Task<ToolSet> EnsureAsync(JobContext ctx, CancellationToken ct)
    {
        await Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var ytdlp = await EnsureYtDlpAsync(ctx, ct).ConfigureAwait(false);
            var ffdir = await EnsureFfmpegAsync(ctx, ct).ConfigureAwait(false);
            var deno = await EnsureDenoAsync(ctx, ct).ConfigureAwait(false);
            return new ToolSet(ytdlp, ffdir, deno);
        }
        finally
        {
            Gate.Release();
        }
    }

    // ---------------- yt-dlp ----------------

    private static string YtDlpUrl()
    {
        const string b = "https://github.com/yt-dlp/yt-dlp/releases/latest/download/";
        return (CurrentOs, IsArm64) switch
        {
            (Os.Windows, false) => b + "yt-dlp.exe",
            (Os.Windows, true) => b + "yt-dlp_arm64.exe",
            (Os.MacOS, _) => b + "yt-dlp_macos", // universal binary
            (Os.Linux, false) => b + "yt-dlp_linux",
            (Os.Linux, true) => b + "yt-dlp_linux_aarch64",
            _ => throw new UserFacingException(ManualHelp),
        };
    }

    private static async Task<string> EnsureYtDlpAsync(JobContext ctx, CancellationToken ct)
    {
        if (File.Exists(YtDlpPath) && await WorksAsync(YtDlpPath, "--version", ct))
            return YtDlpPath;

        try
        {
            ctx.Log("Primeiro uso: baixando yt-dlp…");
            ctx.Status("Baixando yt-dlp…");
            var url = YtDlpUrl();
            var asset = url[(url.LastIndexOf('/') + 1)..];
            var sha = await TryGetExpectedSha256Async(ctx,
                "https://github.com/yt-dlp/yt-dlp/releases/latest/download/SHA2-256SUMS", asset, ct);
            await DownloadWithProgressAsync(ctx, url, YtDlpPath, "yt-dlp", ct, sha);
            PlatformHelper.MakeExecutable(YtDlpPath);
            if (!await WorksAsync(YtDlpPath, "--version", ct))
                throw new IOException("o yt-dlp baixado não executou corretamente");
            ctx.Log($"yt-dlp instalado em {YtDlpPath}");
            return YtDlpPath;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Http.TryDelete(YtDlpPath);
            if (PlatformHelper.FindOnPath("yt-dlp") is { } sys && await WorksAsync(sys, "--version", ct))
            {
                ctx.Log($"[AVISO] Falha ao baixar yt-dlp ({ex.Message}); usando o do sistema: {sys}");
                return sys;
            }
            throw new UserFacingException($"yt-dlp ausente e o download automático falhou: {ex.Message}. {ManualHelp}", ex);
        }
    }

    // ---------------- ffmpeg + ffprobe ----------------

    private static async Task<string> EnsureFfmpegAsync(JobContext ctx, CancellationToken ct)
    {
        if (File.Exists(FfmpegPath) && File.Exists(FfprobePath) && await WorksAsync(FfmpegPath, "-version", ct))
            return AppPaths.BinDir;

        try
        {
            ctx.Log("Primeiro uso: baixando ffmpeg estático (pode levar alguns minutos)…");
            if (CurrentOs == Os.Windows)
            {
                // yt-dlp's FFmpeg-Builds publish a checksums.sha256 covering every asset in the release.
                const string releaseBase = "https://github.com/yt-dlp/FFmpeg-Builds/releases/download/latest/";
                var assetName = IsArm64 ? "ffmpeg-master-latest-winarm64-gpl.zip" : "ffmpeg-master-latest-win64-gpl.zip";
                var sha = await TryGetExpectedSha256Async(ctx, releaseBase + "checksums.sha256", assetName, ct);
                var zip = Path.Combine(AppPaths.CacheDir, "ffmpeg-download.zip");
                try
                {
                    await DownloadWithProgressAsync(ctx, releaseBase + assetName, zip, "ffmpeg", ct, sha);
                    ExtractEntry(zip, "ffmpeg.exe", FfmpegPath);
                    ExtractEntry(zip, "ffprobe.exe", FfprobePath);
                }
                finally { Http.TryDelete(zip); }
            }
            else
            {
                // martin-riedl.de serves native macOS (arm64/x64) and Linux static builds, but no stable checksum
                // file, so these are verified by HTTPS (no downgrade) + size + a mandatory exec test below.
                var os = CurrentOs == Os.MacOS ? "macos" : "linux";
                var arch = IsArm64 ? "arm64" : "amd64";
                ctx.Log("[AVISO] A fonte do ffmpeg para este SO não publica checksum; validando por HTTPS e teste de execução.");
                foreach (var (tool, dest) in new[] { ("ffmpeg", FfmpegPath), ("ffprobe", FfprobePath) })
                {
                    var zip = Path.Combine(AppPaths.CacheDir, $"{tool}-download.zip");
                    try
                    {
                        await DownloadWithProgressAsync(ctx, $"https://ffmpeg.martin-riedl.de/redirect/latest/{os}/{arch}/release/{tool}.zip", zip, tool, ct);
                        ExtractEntry(zip, tool, dest);
                        PlatformHelper.MakeExecutable(dest);
                    }
                    finally { Http.TryDelete(zip); }
                }
            }

            if (!await WorksAsync(FfmpegPath, "-version", ct))
                throw new IOException("o ffmpeg baixado não executou corretamente");
            ctx.Log($"ffmpeg e ffprobe instalados em {AppPaths.BinDir}");
            return AppPaths.BinDir;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Http.TryDelete(FfmpegPath);
            Http.TryDelete(FfprobePath);
            if (PlatformHelper.FindOnPath("ffmpeg") is { } sysFf && PlatformHelper.FindOnPath("ffprobe") is not null)
            {
                ctx.Log($"[AVISO] Falha ao baixar ffmpeg ({ex.Message}); usando o do sistema: {sysFf}");
                return Path.GetDirectoryName(sysFf)!;
            }
            throw new UserFacingException($"ffmpeg/ffprobe ausentes e o download automático falhou: {ex.Message}. {ManualHelp}", ex);
        }
    }

    // ---------------- deno (optional JS runtime that yt-dlp uses for YouTube) ----------------

    private static async Task<string?> EnsureDenoAsync(JobContext ctx, CancellationToken ct)
    {
        if (File.Exists(DenoPath))
            return DenoPath;
        if (PlatformHelper.FindOnPath("deno") is { } sys)
            return sys;

        var target = (CurrentOs, IsArm64) switch
        {
            (Os.Windows, false) => "x86_64-pc-windows-msvc",
            (Os.Windows, true) => "aarch64-pc-windows-msvc",
            (Os.MacOS, false) => "x86_64-apple-darwin",
            (Os.MacOS, true) => "aarch64-apple-darwin",
            (Os.Linux, false) => "x86_64-unknown-linux-gnu",
            (Os.Linux, true) => "aarch64-unknown-linux-gnu",
            _ => null,
        };
        if (target is null)
            return null;

        var zip = Path.Combine(AppPaths.CacheDir, "deno-download.zip");
        var assetName = $"deno-{target}.zip";
        var denoBase = "https://github.com/denoland/deno/releases/latest/download/";
        try
        {
            ctx.Log("Baixando deno (runtime JavaScript que o yt-dlp usa para o YouTube)…");
            var sha = await TryGetExpectedSha256Async(ctx, denoBase + assetName + ".sha256sum", assetName, ct);
            await DownloadWithProgressAsync(ctx, denoBase + assetName, zip, "deno", ct, sha);
            ExtractEntry(zip, PlatformHelper.ExeName("deno"), DenoPath);
            PlatformHelper.MakeExecutable(DenoPath);
            return DenoPath;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Http.TryDelete(DenoPath);
            ctx.Log($"[AVISO] Não foi possível baixar o deno ({ex.Message}). O yt-dlp seguirá sem runtime JS; alguns formatos do YouTube podem faltar.");
            return null;
        }
        finally { Http.TryDelete(zip); }
    }

    // ---------------- helpers ----------------

    private static async Task DownloadWithProgressAsync(JobContext ctx, string url, string dest, string label, CancellationToken ct, string? expectedSha256 = null)
    {
        var lastLogged = -10;
        await Http.DownloadFileAsync(url, dest, (got, total) =>
        {
            if (total is long t && t > 0)
            {
                var pct = (int)(got * 100 / t);
                ctx.Progress(got / (double)t);
                ctx.Status($"Baixando {label}: {pct}% de {PlatformHelper.FormatBytes(t)}");
                if (pct >= lastLogged + 25)
                {
                    lastLogged = pct - pct % 25;
                    ctx.Log($"  {label}: {pct}%");
                }
            }
            else
            {
                ctx.Progress(null);
                ctx.Status($"Baixando {label}: {PlatformHelper.FormatBytes(got)}");
            }
        }, ct, expectedSha256: expectedSha256).ConfigureAwait(false);
        if (expectedSha256 is not null)
            ctx.Log($"  {label}: integridade conferida (SHA-256 OK)");
    }

    /// <summary>
    /// Downloads an official checksum file over HTTPS and returns the SHA-256 for <paramref name="assetFileName"/>,
    /// or null if the checksum file can't be fetched/parsed. A null means "verify by HTTPS + exec test only"; a
    /// returned hash is enforced (download aborts on mismatch).
    /// </summary>
    private static async Task<string?> TryGetExpectedSha256Async(JobContext ctx, string checksumsUrl, string assetFileName, CancellationToken ct)
    {
        try
        {
            var text = await Http.GetStringSecureAsync(checksumsUrl, ct).ConfigureAwait(false);
            foreach (var raw in text.Split('\n'))
            {
                var line = raw.Trim();
                // Get-FileHash style, used by deno's per-asset file: "Hash      : <HEX>"
                var m = HashLineRegex.Match(line);
                if (m.Success)
                    return m.Groups[1].Value;
                // Standard sha256sum style: "<hex>  <name>" or "<hex> *<name>"
                var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2 && parts[^1].TrimStart('*').Equals(assetFileName, StringComparison.OrdinalIgnoreCase)
                    && parts[0].Length is 64 && IsHex(parts[0]))
                    return parts[0];
            }
            ctx.Log($"[AVISO] Checksum para '{assetFileName}' não encontrado no arquivo oficial; seguindo com HTTPS + teste de execução.");
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            ctx.Log($"[AVISO] Não foi possível obter o checksum oficial ({ex.Message}); seguindo com HTTPS + teste de execução.");
        }
        return null;
    }

    private static readonly System.Text.RegularExpressions.Regex HashLineRegex =
        new(@"^Hash\s*:\s*([0-9a-fA-F]{64})$", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

    private static bool IsHex(string s)
    {
        foreach (var c in s)
            if (!Uri.IsHexDigit(c)) return false;
        return true;
    }

    // Hard ceiling so a malformed/hostile archive can't fill the disk. ffmpeg is ~150 MB; 1 GB is ample headroom.
    private const long MaxExtractedBytes = 1L << 30;

    private static void ExtractEntry(string zipPath, string entryFileName, string destination)
    {
        using var archive = ZipFile.OpenRead(zipPath);
        // Match by file name only (ignore any path inside the entry) → the destination is fixed, so no Zip Slip.
        var entry = archive.Entries.FirstOrDefault(e => string.Equals(e.Name, entryFileName, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidDataException($"'{entryFileName}' não encontrado no pacote baixado");
        if (entry.Length > MaxExtractedBytes)
            throw new InvalidDataException($"'{entryFileName}' é grande demais ({entry.Length} bytes); extração abortada.");

        var tmp = destination + ".tmp";
        try
        {
            using (var src = entry.Open())
            using (var dst = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                var buffer = new byte[1 << 16];
                long written = 0;
                int read;
                while ((read = src.Read(buffer, 0, buffer.Length)) > 0)
                {
                    written += read;
                    if (written > MaxExtractedBytes)
                        throw new InvalidDataException($"'{entryFileName}' excedeu o limite de extração; abortado.");
                    dst.Write(buffer, 0, read);
                }
            }
            File.Move(tmp, destination, overwrite: true);
        }
        catch
        {
            Http.TryDelete(tmp);
            throw;
        }
    }

    private static async Task<bool> WorksAsync(string exe, string versionArg, CancellationToken ct)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(60));
            var (code, _, _) = await ProcessRunner.CaptureAsync(exe, [versionArg], timeout.Token).ConfigureAwait(false);
            return code == 0;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return false;
        }
    }
}
