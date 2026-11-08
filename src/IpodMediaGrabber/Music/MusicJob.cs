using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Web;
using IpodMediaGrabber.Infrastructure;
using IpodMediaGrabber.Jobs;
using IpodMediaGrabber.Tools;

namespace IpodMediaGrabber.Music;

/// <summary>
/// YouTube / YouTube Music → MP3 320 kbps (ID3v2.3) with square cover art, title, artist, album, track number and year.
/// Accepts a single song/video or a playlist (detected automatically).
/// </summary>
public sealed partial class MusicJob : Job
{
    private readonly string _url;
    private readonly string _outputRoot;
    private readonly string? _cookieBrowser;

    public MusicJob(string url, string outputRoot, string? cookieBrowser)
        : base("Música", url)
    {
        _url = url;
        _outputRoot = outputRoot;
        _cookieBrowser = cookieBrowser;
    }

    /// <summary>Returns null if the URL is acceptable, otherwise a user-facing reason.</summary>
    public static string? ValidateUrl(string url)
    {
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var u) || (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps))
            return "URL inválida: cole um link completo começando com https://";
        if (string.IsNullOrEmpty(u.Host) || !u.Host.Contains('.'))
            return "URL inválida: domínio ausente.";
        return null;
    }

    /// <summary>
    /// A watch link opened from inside a playlist (watch?v=…&amp;list=…) or a YouTube "Mix" downloads only that song;
    /// a /playlist?list=… (or album/browse) link downloads the whole playlist.
    /// </summary>
    private static bool PrefersSingleItem(Uri u)
    {
        var q = HttpUtility.ParseQueryString(u.Query);
        var hasVideo = !string.IsNullOrEmpty(q["v"]) || u.Host.EndsWith("youtu.be", StringComparison.OrdinalIgnoreCase)
                       || u.AbsolutePath.StartsWith("/shorts/", StringComparison.OrdinalIgnoreCase);
        return hasVideo;
    }

    public override async Task<JobState> RunAsync(JobContext ctx, CancellationToken ct)
    {
        if (ValidateUrl(_url) is { } invalid)
            throw new UserFacingException(invalid);
        var uri = new Uri(_url.Trim());

        ctx.Progress(null);
        ctx.Status("Verificando yt-dlp e ffmpeg…");
        var tools = await ToolManager.EnsureAsync(ctx, ct);

        PlatformHelper.EnsureDirectory(_outputRoot);
        var single = PrefersSingleItem(uri);

        // ---- 1) probe: what is this URL? (fast, no download) ----
        ctx.Status("Analisando o link…");
        ctx.Progress(null);
        var probeArgs = new List<string> { "--ignore-config", "--flat-playlist", "-J", "--no-warnings", "--color", "no_color" };
        if (single) probeArgs.Add("--no-playlist");
        AddCommon(probeArgs, tools);
        probeArgs.AddRange(["--", uri.ToString()]);

        var (probeCode, probeJson, probeErr) = await ProcessRunner.CaptureAsync(tools.YtDlp, probeArgs, ct);
        if (probeCode != 0 || string.IsNullOrWhiteSpace(probeJson))
            throw new UserFacingException(ExplainYtDlpError(probeErr));

        bool isPlaylist;
        string? title;
        int count;
        try
        {
            using var doc = JsonDocument.Parse(probeJson);
            var root = doc.RootElement;
            isPlaylist = root.TryGetProperty("_type", out var t) && t.GetString() == "playlist";
            title = root.TryGetProperty("title", out var tt) ? tt.GetString() : null;
            count = isPlaylist && root.TryGetProperty("entries", out var entries) && entries.ValueKind == JsonValueKind.Array
                ? entries.GetArrayLength() : 1;
        }
        catch (JsonException ex)
        {
            throw new UserFacingException("Resposta inesperada do yt-dlp ao analisar o link. Tente atualizar o yt-dlp.", ex);
        }

        if (isPlaylist && count == 0)
            throw new UserFacingException("A playlist está vazia (ou todos os itens são privados/indisponíveis). Se for uma playlist privada, ative \"Usar cookies do navegador\".");

        ctx.SetTitle(isPlaylist ? $"Playlist: {title} ({count} faixas)" : title ?? _url);
        ctx.Log(isPlaylist ? $"Playlist detectada: \"{title}\" com {count} item(ns)." : $"Item único: \"{title}\".");
        if (single && HttpUtility.ParseQueryString(uri.Query)["list"] is not null)
            ctx.Log("Link de música dentro de playlist: baixando só esta faixa. Para a playlist inteira, use o link …/playlist?list=…");

        // ---- 2) download + convert ----
        var escapedRoot = _outputRoot.Replace("%", "%%"); // '%' is special in yt-dlp output templates
        var outTemplate = isPlaylist
            ? Path.Combine(escapedRoot, "%(playlist_title)s", "%(playlist_index)s - %(title)s.%(ext)s")
            : Path.Combine(escapedRoot, "%(title)s.%(ext)s");

        // The exact download + tag pipeline (unchanged). For a playlist we reuse this identical arg set
        // per track and only add "--playlist-items N", so each track keeps its full playlist context —
        // filename, subfolder, album, track number, square cover and ID3v2.3 tags are byte-for-byte what a
        // single "--yes-playlist" run produces. Only the scheduling changes (overlap, below).
        List<string> BuildArgs()
        {
            var a = new List<string>
            {
                "--ignore-config", "--newline", "--color", "no_color", "--windows-filenames",
                "-x", "--audio-format", "mp3", "--audio-quality", "320K",
                "--embed-metadata", "--embed-thumbnail", "--convert-thumbnails", "jpg",
                // square cover: center-crop the 16:9 thumbnail
                "--ppa", "ThumbnailsConvertor+ffmpeg_o:-c:v mjpeg -qmin 1 -qscale:v 1 -vf crop=\"'if(gt(ih,iw),iw,ih)':'if(gt(iw,ih),ih,iw)'\"",
                // ID3v2.3 everywhere ffmpeg writes the mp3 (best iPod/iTunes compatibility)
                "--ppa", "ExtractAudio+ffmpeg_o:-id3v2_version 3",
                "--ppa", "Metadata+ffmpeg_o:-id3v2_version 3",
                "--ppa", "EmbedThumbnail+ffmpeg_o:-id3v2_version 3",
                // year (4 digits → ID3 TYER): release year if YouTube Music has it, else upload date
                "--parse-metadata", "%(release_year,upload_date)s:(?P<meta_date>\\d{4})",
                // "Artist - Topic" channels → "Artist"
                "--replace-in-metadata", "uploader,artist,creator", " - Topic$", "",
                "-o", outTemplate,
            };
            if (isPlaylist)
            {
                a.AddRange([
                    "--yes-playlist", "--ignore-errors",
                    "--parse-metadata", "%(album,playlist_title)s:%(meta_album)s",
                    "--parse-metadata", "%(playlist_index)s:%(meta_track)s",
                ]);
            }
            else
            {
                a.Add("--no-playlist");
            }
            AddCommon(a, tools);
            return a;
        }

        var files = new List<string>();
        var existing = 0;
        var errors = new List<string>();

        if (!isPlaylist)
        {
            // ===== single item: one process downloads then converts =====
            var args = BuildArgs();
            args.AddRange(["--", uri.ToString()]);

            double pct = 0;
            var lastProgressLog = -1;
            var phase = JobPhase.Downloading;
            void SetPhase(JobPhase p) { if (p != phase) { phase = p; ctx.Phase(p); } }

            void OnLine(string line)
            {
                Match m;
                if ((m = PercentRegex().Match(line)).Success)
                {
                    pct = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                    SetPhase(JobPhase.Downloading);
                    ctx.Status($"Baixando {pct:0}%");
                    ctx.Progress(pct / 100.0);
                    var bucket = (int)pct / 50;
                    if (bucket != lastProgressLog) { lastProgressLog = bucket; ctx.Log(line.Trim()); }
                }
                else if ((m = DestinationRegex().Match(line)).Success)
                {
                    files.Add(m.Groups[1].Value.Trim());
                    SetPhase(JobPhase.Converting);
                    ctx.Status("Convertendo para MP3…");
                    ctx.Progress(null);
                    ctx.Log(line.Trim());
                }
                else if ((m = AlreadyMp3Regex().Match(line)).Success)
                {
                    files.Add(m.Groups[1].Value.Trim()); existing++;
                    ctx.Log(line.Trim());
                }
                else if (line.StartsWith("ERROR:", StringComparison.Ordinal))
                {
                    errors.Add(line);
                    ctx.Log("[ERRO] " + line);
                }
                else if (!string.IsNullOrWhiteSpace(line))
                {
                    ctx.Log(line.Trim());
                }
            }

            ctx.Status("Baixando…");
            ctx.Phase(JobPhase.Downloading);
            var code = await ProcessRunner.RunAsync(tools.YtDlp, args, OnLine, OnLine, ct);

            ctx.SetOutput(_outputRoot);
            if (files.Count > 0)
                await TrySetThumbnailAsync(ctx, tools, files[0], ct);

            if (code == 0 && files.Count > 0)
            {
                ctx.Log(existing > 0 ? $"Pronto (tags atualizadas): {files[0]}" : $"Pronto: {files[0]}");
                return JobState.Done;
            }
            throw new UserFacingException(ExplainYtDlpError(errors));
        }

        // ===== playlist: overlap network (download) and CPU (convert) across tracks =====
        // A small pool runs several per-track pipelines at once: while one track is converting (CPU-bound
        // ffmpeg), the next is already downloading (network), so neither resource idles between tracks.
        // Each track is a full yt-dlp run with "--playlist-items N", so tagging is identical to before.
        var total = count;
        var itemPct = new ConcurrentDictionary<int, double>();
        var itemState = new ConcurrentDictionary<int, char>(); // 'd' = downloading, 'c' = converting, 'x' = done/failed
        var phaseSync = new object();
        var aggPhase = JobPhase.Downloading;

        void Recompute()
        {
            double sum = 0;
            for (var i = 1; i <= total; i++) sum += itemPct.TryGetValue(i, out var v) ? v : 0;
            var vals = itemState.Values;
            var dl = vals.Count(v => v == 'd');
            var cv = vals.Count(v => v == 'c');
            var dn = vals.Count(v => v == 'x');
            var ph = dl > 0 ? JobPhase.Downloading : cv > 0 ? JobPhase.Converting : JobPhase.Downloading;
            lock (phaseSync) { if (ph != aggPhase) { aggPhase = ph; ctx.Phase(ph); } }
            ctx.Progress(sum / (total * 100.0));
            ctx.Status($"{dn}/{total} prontas · {dl} baixando · {cv} convertendo");
        }

        const int maxParallel = 2;
        using var gate = new SemaphoreSlim(Math.Min(maxParallel, Math.Max(1, total)));

        async Task RunItemAsync(int index)
        {
            await gate.WaitAsync(ct).ConfigureAwait(false);
            var produced = false;
            try
            {
                ct.ThrowIfCancellationRequested();
                itemState[index] = 'd';
                itemPct[index] = 0;
                Recompute();

                var a = BuildArgs();
                a.AddRange(["--playlist-items", index.ToString(CultureInfo.InvariantCulture), "--", uri.ToString()]);

                void OnLine(string line)
                {
                    Match m;
                    if ((m = PercentRegex().Match(line)).Success)
                    {
                        itemPct[index] = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                        if (itemState.TryGetValue(index, out var s) && s != 'c') itemState[index] = 'd';
                        Recompute();
                    }
                    else if ((m = DestinationRegex().Match(line)).Success)
                    {
                        lock (files) files.Add(m.Groups[1].Value.Trim());
                        produced = true;
                        itemPct[index] = 100;
                        itemState[index] = 'c'; // download done; converting now
                        Recompute();
                    }
                    else if ((m = AlreadyMp3Regex().Match(line)).Success)
                    {
                        lock (files) files.Add(m.Groups[1].Value.Trim());
                        Interlocked.Increment(ref existing);
                        produced = true;
                        itemPct[index] = 100;
                    }
                    else if (line.StartsWith("ERROR:", StringComparison.Ordinal))
                    {
                        lock (errors) errors.Add(line);
                        ctx.Log($"[ERRO] faixa {index}: {line}");
                    }
                }

                var code = await ProcessRunner.RunAsync(tools.YtDlp, a, OnLine, OnLine, ct).ConfigureAwait(false);
                if (code != 0 && !produced)
                    lock (errors) errors.Add($"ERROR: faixa {index}: yt-dlp terminou com código {code}.");
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                lock (errors) errors.Add($"ERROR: faixa {index}: {ex.Message}");
            }
            finally
            {
                itemPct[index] = 100;
                itemState[index] = 'x';
                Recompute();
                gate.Release();
            }
        }

        ctx.Status("Baixando…");
        ctx.Phase(JobPhase.Downloading);
        ctx.Log($"Processando {total} faixa(s), até {maxParallel} em paralelo (download e conversão sobrepostos).");
        await Task.WhenAll(Enumerable.Range(1, total).Select(RunItemAsync)).ConfigureAwait(false);

        var outFolder = files.Count > 0 ? Path.GetDirectoryName(files[^1]) ?? _outputRoot : _outputRoot;
        ctx.SetOutput(outFolder);

        // Display only: show the embedded cover as the queue thumbnail. Reuses art already embedded by the
        // tagging step (one ffmpeg read); does not change the download or tags.
        if (files.Count > 0)
            await TrySetThumbnailAsync(ctx, tools, files[0], ct);

        if (files.Count >= total && errors.Count == 0)
        {
            ctx.Log(existing > 0
                ? $"Pronto: {files.Count} arquivo(s) MP3 em {outFolder} ({existing} já existia(m) e só teve/tiveram as tags atualizadas)"
                : $"Pronto: {files.Count} arquivo(s) MP3 em {outFolder}");
            return JobState.Done;
        }
        if (files.Count > 0)
        {
            ctx.Log($"[AVISO] {files.Count} de {total} faixa(s) concluída(s); algumas falharam (veja os erros acima).");
            return JobState.DoneWithWarnings;
        }
        throw new UserFacingException(ExplainYtDlpError(errors));
    }

    /// <summary>Display-only: pull the embedded cover out of a finished MP3 for the queue thumbnail (best-effort).</summary>
    private static async Task TrySetThumbnailAsync(JobContext ctx, ToolSet tools, string mp3Path, CancellationToken ct)
    {
        try
        {
            if (!File.Exists(mp3Path))
                return;
            var ffmpeg = Path.Combine(tools.FfmpegDir, PlatformHelper.ExeName("ffmpeg"));
            if (!File.Exists(ffmpeg))
                return;

            var outJpg = Path.Combine(AppPaths.CacheDir, "thumb-" + Guid.NewGuid().ToString("N") + ".jpg");
            try
            {
                await ProcessRunner.CaptureAsync(ffmpeg,
                    ["-y", "-i", mp3Path, "-an", "-map", "0:v:0", "-frames:v", "1", outJpg], ct);
                if (File.Exists(outJpg))
                {
                    var bytes = await File.ReadAllBytesAsync(outJpg, ct);
                    if (bytes.Length > 0)
                    {
                        using var ms = new MemoryStream(bytes);
                        ctx.SetThumbnail(Avalonia.Media.Imaging.Bitmap.DecodeToWidth(ms, 96));
                    }
                }
            }
            finally { Http.TryDelete(outJpg); }
        }
        catch { /* thumbnail is best-effort and must never affect the download */ }
    }

    private void AddCommon(List<string> args, ToolSet tools)
    {
        args.AddRange(["--ffmpeg-location", tools.FfmpegDir]);
        if (tools.Deno is not null)
            args.AddRange(["--js-runtimes", $"deno:{tools.Deno}"]);
        if (!string.IsNullOrWhiteSpace(_cookieBrowser))
            args.AddRange(["--cookies-from-browser", _cookieBrowser]);
    }

    private string ExplainYtDlpError(IEnumerable<string> stderr)
    {
        var lines = stderr.Where(l => l.Contains("ERROR", StringComparison.Ordinal)).ToList();
        var err = lines.LastOrDefault() ?? stderr.LastOrDefault(l => !string.IsNullOrWhiteSpace(l)) ?? "erro desconhecido";
        var all = string.Join("\n", lines);

        if (all.Contains("Unsupported URL", StringComparison.OrdinalIgnoreCase) || all.Contains("is not a valid URL", StringComparison.OrdinalIgnoreCase)
            || all.Contains("[generic]", StringComparison.Ordinal) && all.Contains("Unable to download webpage", StringComparison.OrdinalIgnoreCase))
            return $"URL inválida, inexistente ou não suportada. Cole o link de uma música, vídeo ou playlist do YouTube/YouTube Music. Detalhe: {err}";
        if (all.Contains("Unable to download webpage", StringComparison.OrdinalIgnoreCase) || all.Contains("getaddrinfo", StringComparison.OrdinalIgnoreCase)
            || all.Contains("timed out", StringComparison.OrdinalIgnoreCase))
            return $"Falha de rede ao acessar o link. Verifique sua conexão. Detalhe: {err}";
        if (all.Contains("could not find", StringComparison.OrdinalIgnoreCase) && all.Contains("cookies", StringComparison.OrdinalIgnoreCase)
            || all.Contains("Could not copy", StringComparison.OrdinalIgnoreCase) && all.Contains("cookie", StringComparison.OrdinalIgnoreCase)
            || all.Contains("Failed to decrypt", StringComparison.OrdinalIgnoreCase))
            return $"Não foi possível ler os cookies do {_cookieBrowser}. Feche o navegador e tente de novo, ou use o Firefox (Chrome/Edge no Windows bloqueiam a leitura). Detalhe: {err}";
        if (all.Contains("Sign in", StringComparison.OrdinalIgnoreCase) || all.Contains("Private video", StringComparison.OrdinalIgnoreCase)
            || all.Contains("members-only", StringComparison.OrdinalIgnoreCase) || all.Contains("age", StringComparison.OrdinalIgnoreCase) && all.Contains("confirm", StringComparison.OrdinalIgnoreCase))
            return $"O YouTube exige login para este conteúdo. Ative \"Usar cookies do navegador\" (com o navegador onde você está logado). Detalhe: {err}";
        if (all.Contains("does not exist", StringComparison.OrdinalIgnoreCase) || all.Contains("Video unavailable", StringComparison.OrdinalIgnoreCase))
            return $"Conteúdo indisponível ou removido. Detalhe: {err}";
        if (all.Contains("HTTP Error 403", StringComparison.OrdinalIgnoreCase) || all.Contains("nsig", StringComparison.OrdinalIgnoreCase))
            return $"O YouTube recusou o download — normalmente resolvido com \"Atualizar yt-dlp\". Detalhe: {err}";
        if (all.Contains("Unable to create directory", StringComparison.OrdinalIgnoreCase) || all.Contains("Unable to open", StringComparison.OrdinalIgnoreCase) && all.Contains("for writing", StringComparison.OrdinalIgnoreCase))
            return PlatformHelper.DescribeWriteFailure(_outputRoot, new IOException(err));
        return $"yt-dlp falhou: {err}";
    }

    [GeneratedRegex(@"^\[download\]\s+(\d+(?:\.\d+)?)%")]
    private static partial Regex PercentRegex();

    [GeneratedRegex(@"^\[ExtractAudio\] Destination: (.+)$")]
    private static partial Regex DestinationRegex();

    [GeneratedRegex(@"^\[ExtractAudio\] Not converting audio (.+); file is already in target format")]
    private static partial Regex AlreadyMp3Regex();
}

/// <summary>Runs "yt-dlp -U" on the app's own copy.</summary>
public sealed class UpdateYtDlpJob : Job
{
    public UpdateYtDlpJob() : base("Música", "Atualizar yt-dlp") { }

    public override async Task<JobState> RunAsync(JobContext ctx, CancellationToken ct)
    {
        ctx.Progress(null);
        var tools = await ToolManager.EnsureAsync(ctx, ct);
        if (!string.Equals(tools.YtDlp, ToolManager.YtDlpPath, StringComparison.OrdinalIgnoreCase))
            throw new UserFacingException($"O yt-dlp em uso é o do sistema ({tools.YtDlp}); atualize-o pelo seu gerenciador de pacotes.");

        ctx.Status("Atualizando yt-dlp…");
        var code = await ProcessRunner.RunAsync(tools.YtDlp, ["-U"], l => ctx.Log(l), l => ctx.Log(l), ct);
        if (code != 0)
            throw new UserFacingException("Falha ao atualizar o yt-dlp (veja o log).");
        return JobState.Done;
    }
}
