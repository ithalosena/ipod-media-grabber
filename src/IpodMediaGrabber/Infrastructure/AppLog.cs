using System.Text.RegularExpressions;

namespace IpodMediaGrabber.Infrastructure;

/// <summary>App-wide log: lines go to the on-screen log (via <see cref="LineWritten"/>) and to a daily file in the data folder.</summary>
public static partial class AppLog
{
    private static readonly object FileLock = new();

    /// <summary>Raised from any thread. Subscribers must marshal to the UI thread.</summary>
    public static event Action<string>? LineWritten;

    public static void Write(string message)
    {
        var line = $"{DateTime.Now:HH:mm:ss}  {Scrub(message)}";
        WriteFileRaw(line);
        LineWritten?.Invoke(line);
    }

    public static void WriteFile(string text) => WriteFileRaw(Scrub(text));

    private static void WriteFileRaw(string text)
    {
        try
        {
            lock (FileLock)
            {
                var path = Path.Combine(AppPaths.LogDir, $"{DateTime.Now:yyyy-MM-dd}.log");
                var isNew = !File.Exists(path);
                File.AppendAllText(path, text + Environment.NewLine);
                if (isNew)
                    PlatformHelper.RestrictToUser(path); // logs may hold URLs/paths; keep them user-only on Unix
            }
        }
        catch
        {
            // logging must never take the app down
        }
    }

    /// <summary>
    /// Defense in depth: strip anything secret-shaped before it can reach the log file or the on-screen log —
    /// the Audible login authorization code, Amazon device tokens, and token/cookie JSON values.
    /// </summary>
    internal static string Scrub(string s)
    {
        if (string.IsNullOrEmpty(s))
            return s;
        s = AuthCodeRegex().Replace(s, "$1<redigido>");
        s = AmazonTokenRegex().Replace(s, "At**|<redigido>");
        s = SecretFieldRegex().Replace(s, "$1<redigido>");
        return s;
    }

    // openid.oa2.authorization_code=... in the post-login redirect URL
    [GeneratedRegex(@"(openid\.oa2\.authorization_code=)[^\s&""']+", RegexOptions.IgnoreCase)]
    private static partial Regex AuthCodeRegex();

    // Amazon access/refresh/ADP tokens: Atna|…, Atnr|…, Atza|…, etc.
    [GeneratedRegex(@"\bAt[a-z]{2}\|[^\s""'&]+")]
    private static partial Regex AmazonTokenRegex();

    // JSON/assignment values for known secret fields
    [GeneratedRegex(@"(""?(?:access_token|refresh_token|adp_token|private_key|website_cookies|store_authentication_cookie|password)""?\s*[:=]\s*""?)[^""'\s,}]+", RegexOptions.IgnoreCase)]
    private static partial Regex SecretFieldRegex();
}
