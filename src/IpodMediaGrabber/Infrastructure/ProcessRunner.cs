using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace IpodMediaGrabber.Infrastructure;

public static class ProcessRunner
{
    /// <summary>
    /// Runs an external program without a shell (arguments are passed verbatim), streaming stdout/stderr
    /// line by line. Cancelling kills the whole process tree.
    /// </summary>
    public static async Task<int> RunAsync(
        string exe,
        IEnumerable<string> args,
        Action<string>? onStdout,
        Action<string>? onStderr,
        CancellationToken ct,
        string? workingDirectory = null)
    {
        var psi = new ProcessStartInfo(exe)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = workingDirectory ?? AppPaths.CacheDir,
        };
        foreach (var a in args)
            psi.ArgumentList.Add(a);

        // yt-dlp is a frozen Python app: force UTF-8 on redirected pipes (Windows defaults to the ANSI code page).
        psi.Environment["PYTHONIOENCODING"] = "utf-8";
        psi.Environment["PYTHONUTF8"] = "1";

        using var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
        p.OutputDataReceived += (_, e) => { if (e.Data is not null) onStdout?.Invoke(e.Data); };
        p.ErrorDataReceived += (_, e) => { if (e.Data is not null) onStderr?.Invoke(e.Data); };

        try
        {
            if (!p.Start())
                throw new UserFacingException($"Não foi possível iniciar '{exe}'.");
        }
        catch (Win32Exception ex)
        {
            throw new UserFacingException($"Não foi possível executar '{exe}': {ex.Message}. O arquivo existe e tem permissão de execução?", ex);
        }

        p.BeginOutputReadLine();
        p.BeginErrorReadLine();

        using (ct.Register(() => { try { if (!p.HasExited) p.Kill(entireProcessTree: true); } catch { /* already gone */ } }))
        {
            await p.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        }

        ct.ThrowIfCancellationRequested();
        return p.ExitCode;
    }

    /// <summary>Runs and captures stdout as one string (for small/medium outputs such as JSON).</summary>
    public static async Task<(int ExitCode, string Stdout, List<string> Stderr)> CaptureAsync(
        string exe, IEnumerable<string> args, CancellationToken ct)
    {
        var sb = new StringBuilder();
        var err = new List<string>();
        var code = await RunAsync(exe, args, l => sb.AppendLine(l), l => { lock (err) err.Add(l); }, ct).ConfigureAwait(false);
        return (code, sb.ToString(), err);
    }
}
