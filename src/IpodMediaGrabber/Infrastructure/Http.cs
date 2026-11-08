using System.Net;
using System.Security.Cryptography;

namespace IpodMediaGrabber.Infrastructure;

public static class Http
{
    public static HttpClient Client { get; } = Create();

    private static HttpClient Create()
    {
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 10,
            ConnectTimeout = TimeSpan.FromSeconds(30),
            // Enforce modern TLS; never silently fall back to an older protocol.
            SslOptions = new System.Net.Security.SslClientAuthenticationOptions
            {
                EnabledSslProtocols = System.Security.Authentication.SslProtocols.Tls12 | System.Security.Authentication.SslProtocols.Tls13,
            },
        };
        var c = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("ipod-media-grabber/1.0");
        return c;
    }

    /// <summary>
    /// Streams a URL to <paramref name="destination"/> (via a .part file, moved into place only after it is fully
    /// written and — when <paramref name="expectedSha256"/> is given — its SHA-256 matches).
    /// HTTPS is required and a redirect that would downgrade to http is rejected.
    /// <paramref name="progress"/> receives (bytesReceived, totalBytes or null).
    /// </summary>
    public static async Task DownloadFileAsync(
        string url,
        string destination,
        Action<long, long?>? progress,
        CancellationToken ct,
        string? userAgent = null,
        string? expectedSha256 = null)
    {
        RequireHttps(url);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var part = destination + ".part";

        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        if (userAgent is not null)
        {
            req.Headers.UserAgent.Clear();
            req.Headers.TryAddWithoutValidation("User-Agent", userAgent);
        }

        using var resp = await Client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);

        // Reject an http:// endpoint reached via redirect (downgrade attack / misconfig).
        if (resp.RequestMessage?.RequestUri is { } finalUri && !finalUri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase))
            throw new UserFacingException($"Download recusado: a conexão caiu para HTTP (não seguro) em {finalUri.Host}.");

        if (!resp.IsSuccessStatusCode)
            throw new HttpRequestException($"HTTP {(int)resp.StatusCode} {resp.ReasonPhrase} ao baixar {new Uri(url).Host}", null, resp.StatusCode);

        var total = resp.Content.Headers.ContentLength;
        long received = 0;
        var lastReport = DateTime.MinValue;
        using var hasher = expectedSha256 is null ? null : IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        try
        {
            await using (var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
            await using (var dst = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true))
            {
                var buffer = new byte[1 << 16];
                int read;
                while ((read = await src.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                {
                    await dst.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                    hasher?.AppendData(buffer, 0, read);
                    received += read;
                    if ((DateTime.UtcNow - lastReport).TotalMilliseconds > 250)
                    {
                        lastReport = DateTime.UtcNow;
                        progress?.Invoke(received, total);
                    }
                }
            }

            if (total is long t && received != t)
                throw new IOException($"Download incompleto ({received} de {t} bytes).");

            if (hasher is not null && expectedSha256 is not null)
            {
                var actual = Convert.ToHexString(hasher.GetHashAndReset());
                if (!actual.Equals(expectedSha256, StringComparison.OrdinalIgnoreCase))
                    throw new UserFacingException(
                        $"Verificação de integridade falhou: o arquivo baixado de {new Uri(url).Host} não confere com o checksum oficial " +
                        $"(esperado {expectedSha256[..12]}…, obtido {actual[..12]}…). Download abortado por segurança.");
            }

            progress?.Invoke(received, total);
            File.Move(part, destination, overwrite: true);
        }
        catch
        {
            TryDelete(part);
            throw;
        }
    }

    /// <summary>Fetches a small text resource over HTTPS (e.g. a checksum file).</summary>
    public static async Task<string> GetStringSecureAsync(string url, CancellationToken ct)
    {
        RequireHttps(url);
        using var resp = await Client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (resp.RequestMessage?.RequestUri is { } finalUri && !finalUri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase))
            throw new UserFacingException($"Conexão caiu para HTTP (não seguro) em {finalUri.Host}.");
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
    }

    public static async Task<byte[]> GetBytesSecureAsync(string url, CancellationToken ct)
    {
        RequireHttps(url);
        return await Client.GetByteArrayAsync(url, ct).ConfigureAwait(false);
    }

    private static void RequireHttps(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || !u.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase))
            throw new UserFacingException($"Endereço inseguro ou inválido (apenas HTTPS é permitido): {url}");
    }

    public static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { /* best effort */ }
    }
}
