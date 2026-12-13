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
/// YouTube / YouTube Music → MP3 320 kbps (ID3v2.3) with square cover art, title, artist, album artist, album,
/// track number and year. Accepts a single song/video, a playlist/album, or an artist link (whole discography) —
/// detected automatically.
/// </summary>
public sealed partial class MusicJob : Job
{
    private readonly string _url;
    private readonly string _outputRoot;
    private readonly string? _cookieBrowser;
    private readonly Func<string, IReadOnlyList<ReleaseChoice>, Task<IReadOnlyList<int>?>>? _pickReleases;

    /// <param name="pickReleases">
    /// For an artist link: shows the artist name + releases and returns the indexes to download
    /// (null = canceled). When not given, every release (minus singles already inside an album) is downloaded.
    /// </param>
    public MusicJob(string url, string outputRoot, string? cookieBrowser,
        Func<string, IReadOnlyList<ReleaseChoice>, Task<IReadOnlyList<int>?>>? pickReleases = null)
        : base("Música", url)
    {
        _url = url;
        _outputRoot = outputRoot;
        _cookieBrowser = cookieBrowser;
        _pickReleases = pickReleases;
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
    internal static bool PrefersSingleItem(Uri u)
    {
        var q = HttpUtility.ParseQueryString(u.Query);
        var hasVideo = !string.IsNullOrEmpty(q["v"]) || u.Host.EndsWith("youtu.be", StringComparison.OrdinalIgnoreCase)
                       || u.AbsolutePath.StartsWith("/shorts/", StringComparison.OrdinalIgnoreCase);
        return hasVideo;
    }

    /// <summary>
    /// An artist/channel link (music.youtube.com/channel/UC…, youtube.com/@artist, /channel/UC…, /c/…, /user/…)
    /// means "the whole discography": returns that channel's "releases" tab URL, or null for any other link.
    /// </summary>
    internal static string? ArtistReleasesUrl(Uri u)
    {
        if (!u.Host.EndsWith("youtube.com", StringComparison.OrdinalIgnoreCase))
            return null;
        var segs = u.AbsolutePath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segs.Length == 0)
            return null;

        string? channel = null;
        if (segs[0].StartsWith('@') && segs[0].Length > 1)
            channel = segs[0];
        else if (segs.Length >= 2 && segs[0] is "channel" or "c" or "user")
            channel = $"{segs[0]}/{segs[1]}";
        else if (segs.Length >= 2 && segs[0] == "browse" && segs[1].StartsWith("UC", StringComparison.Ordinal))
            channel = $"channel/{segs[1]}";

        return channel is null ? null : $"https://www.youtube.com/{channel}/releases";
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

        if (ArtistReleasesUrl(uri) is { } releasesUrl)
            return await RunDiscographyAsync(ctx, tools, releasesUrl, ct);

        var single = PrefersSingleItem(uri);

        // ---- 1) probe: what is this URL? (fast, no download) ----
        ctx.Status("Analisando o link…");
        ctx.Progress(null);
        var probe = await ProbeAsync(tools, uri.ToString(), single, ct)
            ?? throw new UserFacingException("Resposta inesperada do yt-dlp ao analisar o link. Tente atualizar o yt-dlp.");
        var (isPlaylist, playlistId, title, entries, albumThumbs) = probe;
        var count = isPlaylist ? entries.Count : 1;

        if (isPlaylist && count == 0)
            throw new UserFacingException("A playlist está vazia (ou todos os itens são privados/indisponíveis). Se for uma playlist privada, ative \"Usar cookies do navegador\".");

        ctx.SetTitle(isPlaylist ? $"Playlist: {title} ({count} faixas)" : title ?? _url);
        ctx.Log(isPlaylist ? $"Playlist detectada: \"{title}\" com {count} item(ns)." : $"Item único: \"{title}\".");
        if (single && HttpUtility.ParseQueryString(uri.Query)["list"] is not null)
            ctx.Log("Link de música dentro de playlist: baixando só esta faixa. Para a playlist inteira, use o link …/playlist?list=…");

        if (!isPlaylist)
            return await RunSingleAsync(ctx, tools, uri.ToString(), ct);

        // An album (YouTube Music "OLAK5uy_…" list) doesn't need a playlist file; a real playlist gets a .m3u8.
        var isAlbum = playlistId?.StartsWith("OLAK5uy_", StringComparison.Ordinal) == true;
        var errors = new List<string>();
        var r = await RunPlaylistAsync(ctx, tools, uri.ToString(), title ?? "Playlist", count, _outputRoot,
            forcedAlbumArtist: null, isAlbum, isAlbum ? albumThumbs : [], f => f, "", errors, ct);

        ctx.SetOutput(r.Folder ?? _outputRoot);
        if (r.FirstFile is not null)
            await TrySetThumbnailAsync(ctx, tools, r.FirstFile, ct);

        if (r.Files >= r.Total && errors.Count == 0)
            return JobState.Done;
        if (r.Files > 0)
        {
            ctx.Log($"[AVISO] {r.Files} de {r.Total} faixa(s) concluída(s); algumas falharam (veja os erros acima).");
            return JobState.DoneWithWarnings;
        }
        throw new UserFacingException(ExplainYtDlpError(errors));
    }

    internal sealed record ProbeEntry(string? Title, string? Uploader, string? Url);

    /// <param name="Thumbs">The playlist's own image URLs, largest first (for an album: the album cover).</param>
    internal sealed record Probe(bool IsPlaylist, string? Id, string? Title, List<ProbeEntry> Entries, List<string> Thumbs);

    /// <summary>Flat (no download) look at a URL. Null when yt-dlp's answer can't be parsed.</summary>
    private async Task<Probe?> ProbeAsync(
        ToolSet tools, string url, bool noPlaylist, CancellationToken ct)
    {
        var probeArgs = new List<string> { "--ignore-config", "--flat-playlist", "-J", "--no-warnings", "--color", "no_color" };
        if (noPlaylist) probeArgs.Add("--no-playlist");
        AddCommon(probeArgs, tools);
        probeArgs.AddRange(["--", url]);

        var (probeCode, probeJson, probeErr) = await ProcessRunner.CaptureAsync(tools.YtDlp, probeArgs, ct).ConfigureAwait(false);
        if (probeCode != 0 || string.IsNullOrWhiteSpace(probeJson))
            throw new UserFacingException(ExplainYtDlpError(probeErr));

        return ParseProbe(probeJson);
    }

    /// <summary>Reads yt-dlp's "-J --flat-playlist" answer. Null when it isn't valid JSON.</summary>
    internal static Probe? ParseProbe(string probeJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(probeJson);
            var root = doc.RootElement;
            static string? Str(JsonElement e, string name) =>
                e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

            var isPlaylist = Str(root, "_type") == "playlist";
            var entries = new List<ProbeEntry>();
            if (isPlaylist && root.TryGetProperty("entries", out var arr) && arr.ValueKind == JsonValueKind.Array)
                foreach (var e in arr.EnumerateArray())
                    entries.Add(new ProbeEntry(Str(e, "title"), Str(e, "channel") ?? Str(e, "uploader"), Str(e, "url")));

            var thumbs = new List<(int W, string Url)>();
            if (isPlaylist && root.TryGetProperty("thumbnails", out var th) && th.ValueKind == JsonValueKind.Array)
                foreach (var t in th.EnumerateArray())
                    if (Str(t, "url") is { } tu && tu.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                        thumbs.Add((t.TryGetProperty("width", out var w) && w.ValueKind == JsonValueKind.Number ? w.GetInt32() : 0, tu));

            var title = Str(root, "title");
            if (isPlaylist && Str(root, "channel") is { } ch && title is not null && title.EndsWith(" - Releases", StringComparison.Ordinal))
                title = ch; // releases tab: report the artist name
            return new Probe(isPlaylist, Str(root, "id"), title, entries,
                thumbs.OrderByDescending(t => t.W).Select(t => t.Url).Distinct().ToList());
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The exact download + convert + tag pipeline. A playlist reuses it per track with "--playlist-items N".</summary>
    private List<string> BuildArgs(ToolSet tools, bool isPlaylist, string outputRoot, string metaFile)
    {
        var escapedRoot = outputRoot.Replace("%", "%%"); // '%' is special in yt-dlp output templates
        var outTemplate = isPlaylist
            ? Path.Combine(escapedRoot, "%(playlist_title)s", "%(playlist_index)s - %(title)s.%(ext)s")
            : Path.Combine(escapedRoot, "%(title)s.%(ext)s");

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
            // what yt-dlp knows about the track, for the album-artist/title pass and the .m3u8 (see TrackTagger)
            "--print-to-file", TrackTagger.PrintTemplate, metaFile.Replace("%", "%%"),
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

    private static string NewMetaFile(string suffix) =>
        Path.Combine(AppPaths.CacheDir, $"meta-{Guid.NewGuid():N}-{suffix}.json");

    private static TrackInfo? ReadMeta(string metaFile, int fallbackIndex)
    {
        try
        {
            return File.Exists(metaFile) ? TrackTagger.Parse(File.ReadAllText(metaFile), fallbackIndex) : null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    // ===== single item: one process downloads then converts =====
    private async Task<JobState> RunSingleAsync(JobContext ctx, ToolSet tools, string url, CancellationToken ct)
    {
        var files = new List<string>();
        var existing = 0;
        var errors = new List<string>();
        var metaFile = NewMetaFile("single");
        try
        {
            var args = BuildArgs(tools, isPlaylist: false, _outputRoot, metaFile);
            args.AddRange(["--", url]);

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
            if (code != 0 || files.Count == 0)
                throw new UserFacingException(ExplainYtDlpError(errors));

            // album artist + clean title (keeps iTunes from splitting albums by featured artist)
            if (ReadMeta(metaFile, 1) is { } info)
            {
                ctx.Status("Ajustando tags…");
                var tags = TrackTagger.ResolveAlbum([info], fallbackAlbum: null, forcedAlbumArtist: null)[0];
                if (await TrackTagger.RetagAsync(tools.FfmpegDir, tags, coverJpg: null, ct))
                    ctx.Log($"Tags: \"{tags.Title}\" — {tags.Artist} (artista do álbum: {tags.AlbumArtist})");
            }

            await TrySetThumbnailAsync(ctx, tools, files[0], ct);
            ctx.Log(existing > 0 ? $"Pronto (tags atualizadas): {files[0]}" : $"Pronto: {files[0]}");
            return JobState.Done;
        }
        finally
        {
            Http.TryDelete(metaFile);
        }
    }

    private sealed record PlaylistResult(int Files, int Total, string? Folder, string? FirstFile);

    // ===== playlist: overlap network (download) and CPU (convert) across tracks =====
    // A small pool runs several per-track pipelines at once: while one track is converting (CPU-bound
    // ffmpeg), the next is already downloading (network), so neither resource idles between tracks.
    // Each track is a full yt-dlp run with "--playlist-items N". When all are done, one pass gives the
    // whole album a single Album Artist (so iTunes shows ONE album) and optionally writes a .m3u8.
    private async Task<PlaylistResult> RunPlaylistAsync(
        JobContext ctx, ToolSet tools, string url, string playlistTitle, int total, string outputRoot,
        string? forcedAlbumArtist, bool isAlbum, IReadOnlyList<string> albumCoverUrls, Func<double, double> mapProgress, string statusPrefix,
        List<string> errors, CancellationToken ct)
    {
        var files = new List<string>();
        var existing = 0;
        var itemPct = new ConcurrentDictionary<int, double>();
        var itemState = new ConcurrentDictionary<int, char>(); // 'd' = downloading, 'c' = converting, 'x' = done/failed
        var phaseSync = new object();
        var aggPhase = JobPhase.Downloading;
        var runId = Guid.NewGuid().ToString("N");
        string MetaFile(int index) => Path.Combine(AppPaths.CacheDir, $"meta-{runId}-{index}.json");
        string? albumCover = null;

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
            ctx.Progress(mapProgress(sum / (total * 100.0) * 0.97)); // last 3% = tag pass
            ctx.Status($"{statusPrefix}{dn}/{total} prontas · {dl} baixando · {cv} convertendo");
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

                // YouTube sometimes answers a transient "HTTP Error 403" for one track; a fresh run of that
                // track almost always works, so retry before reporting it as failed.
                const int maxAttempts = 3;
                for (var attempt = 1; attempt <= maxAttempts && !produced; attempt++)
                {
                    var attemptErrors = new List<string>();
                    if (attempt > 1)
                    {
                        ctx.Log($"{statusPrefix}faixa {index}: tentando de novo ({attempt}/{maxAttempts})…");
                        await Task.Delay(TimeSpan.FromSeconds(8 * (attempt - 1)), ct).ConfigureAwait(false);
                        itemState[index] = 'd';
                        itemPct[index] = 0;
                        Recompute();
                    }

                    var a = BuildArgs(tools, isPlaylist: true, outputRoot, MetaFile(index));
                    a.AddRange(["--playlist-items", index.ToString(CultureInfo.InvariantCulture), "--", url]);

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
                            attemptErrors.Add(line);
                        }
                    }

                    var code = await ProcessRunner.RunAsync(tools.YtDlp, a, OnLine, OnLine, ct).ConfigureAwait(false);
                    if (produced)
                        break;
                    if (attemptErrors.Count == 0)
                        attemptErrors.Add($"ERROR: faixa {index}: yt-dlp terminou com código {code}.");

                    // removed/private/blocked videos won't come back: don't waste retries on them
                    // "confirm you're not a bot" is YouTube rate-limiting: it passes after a pause, so it's retried
                    var permanent = !attemptErrors.Any(e => e.Contains("not a bot", StringComparison.OrdinalIgnoreCase)) && attemptErrors.Any(e =>
                        e.Contains("unavailable", StringComparison.OrdinalIgnoreCase) || e.Contains("Private video", StringComparison.OrdinalIgnoreCase)
                        || e.Contains("Sign in", StringComparison.OrdinalIgnoreCase) || e.Contains("removed", StringComparison.OrdinalIgnoreCase)
                        || e.Contains("copyright", StringComparison.OrdinalIgnoreCase) || e.Contains("members-only", StringComparison.OrdinalIgnoreCase));
                    if (permanent || attempt == maxAttempts)
                    {
                        lock (errors) errors.AddRange(attemptErrors);
                        foreach (var e in attemptErrors)
                            ctx.Log($"[ERRO] {statusPrefix}faixa {index}: {e}");
                        break;
                    }
                }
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

        try
        {
            ctx.Status($"{statusPrefix}Baixando…");
            ctx.Phase(JobPhase.Downloading);
            ctx.Log($"Processando {total} faixa(s) de \"{playlistTitle}\", até {maxParallel} em paralelo (download e conversão sobrepostos).");
            await Task.WhenAll(Enumerable.Range(1, total).Select(RunItemAsync)).ConfigureAwait(false);

            var outFolder = files.Count > 0 ? Path.GetDirectoryName(files[^1]) : null;

            // ---- album grouping: one Album Artist per album, clean titles, optional playlist file ----
            var infos = Enumerable.Range(1, total)
                .Select(i => ReadMeta(MetaFile(i), i))
                .OfType<TrackInfo>()
                .OrderBy(t => t.Index)
                .ToList();
            if (infos.Count > 0)
            {
                ctx.Phase(JobPhase.Converting);
                var resolved = TrackTagger.ResolveAlbum(infos, playlistTitle, forcedAlbumArtist, forceAlbum: isAlbum);

                // Album: every track gets the album's real cover. Each track's own thumbnail is a frame of its
                // music/lyric video, so without this one album shows a different picture per track.
                if (isAlbum && albumCoverUrls.Count > 0)
                {
                    ctx.Status($"{statusPrefix}Baixando a capa do álbum…");
                    albumCover = await TrackTagger.DownloadAlbumCoverAsync(albumCoverUrls, tools.FfmpegDir, ct).ConfigureAwait(false);
                    ctx.Log(albumCover is not null
                        ? $"Capa do álbum \"{playlistTitle}\" aplicada em todas as faixas."
                        : $"[AVISO] Capa do álbum \"{playlistTitle}\" indisponível; mantendo a miniatura de cada faixa.");
                }
                var done = 0;
                foreach (var tags in resolved)
                {
                    ct.ThrowIfCancellationRequested();
                    ctx.Status($"{statusPrefix}Ajustando tags… {++done}/{resolved.Count}");
                    try
                    {
                        if (!await TrackTagger.RetagAsync(tools.FfmpegDir, tags, albumCover, ct).ConfigureAwait(false))
                            ctx.Log($"[AVISO] Não foi possível ajustar as tags de: {tags.Info.FilePath}");
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        ctx.Log($"[AVISO] Tags não ajustadas ({ex.Message}): {tags.Info.FilePath}");
                    }
                }

                var albumArtists = resolved.Select(r => r.AlbumArtist).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                ctx.Log(albumArtists.Count == 1
                    ? $"Artista do álbum: {albumArtists[0]} (todas as {resolved.Count} faixas agrupadas num álbum só no iTunes)."
                    : $"Artistas de álbum: {string.Join("; ", albumArtists)}.");

                if (!isAlbum) // a real playlist: also give iTunes a playlist file
                {
                    try
                    {
                        var m3u = TrackTagger.WritePlaylist(outputRoot, playlistTitle, resolved);
                        ctx.Log($"Playlist para o iTunes: {m3u}  (iTunes → Arquivo → Biblioteca → Importar Playlist…)");
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        ctx.Log($"[AVISO] Não foi possível gravar o arquivo de playlist: {ex.Message}");
                    }
                }
            }
            ctx.Progress(mapProgress(1));

            if (files.Count > 0)
                ctx.Log(existing > 0
                    ? $"Pronto: {files.Count} arquivo(s) MP3 em {outFolder} ({existing} já existia(m) e só teve/tiveram as tags atualizadas)"
                    : $"Pronto: {files.Count} arquivo(s) MP3 em {outFolder}");
            return new PlaylistResult(files.Count, total, outFolder, files.Count > 0 ? files[0] : null);
        }
        finally
        {
            for (var i = 1; i <= total; i++)
                Http.TryDelete(MetaFile(i));
            if (albumCover is not null)
                Http.TryDelete(albumCover);
        }
    }

    internal sealed record Release(string Title, string Url, int Count, HashSet<string> Songs, List<string> Thumbs);

    // ===== artist link: releases (albums, EPs, singles) from the channel's "releases" tab =====
    private async Task<JobState> RunDiscographyAsync(JobContext ctx, ToolSet tools, string releasesUrl, CancellationToken ct)
    {
        ctx.Status("Analisando a discografia…");
        ctx.Progress(null);
        ctx.Log($"Link de artista: buscando a discografia em {releasesUrl}");

        Probe? probe;
        try
        {
            probe = await ProbeAsync(tools, releasesUrl, noPlaylist: false, ct);
        }
        catch (UserFacingException ex)
        {
            throw new UserFacingException(
                "Não encontrei a discografia desse canal (ele precisa ter a aba \"Lançamentos\" no YouTube — canais oficiais de artista têm). " +
                $"Tente o link de um álbum ou playlist. Detalhe: {ex.Message}", ex);
        }
        var listed = probe?.Entries.Where(e => !string.IsNullOrEmpty(e.Url)).ToList() ?? [];
        if (probe is null || listed.Count == 0)
            throw new UserFacingException("Esse canal não tem lançamentos (álbuns/singles) listados. Tente o link de um álbum ou playlist.");

        var artist = TrackTagger.CleanChannel(probe.Title) ?? "Artista";
        ctx.SetTitle($"Discografia: {artist}");

        // ---- look inside every release (flat, fast) ----
        var releases = new Release?[listed.Count];
        var probed = 0;
        using (var gate = new SemaphoreSlim(4))
        {
            await Task.WhenAll(listed.Select(async (e, i) =>
            {
                await gate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    var p = await ProbeAsync(tools, e.Url!, noPlaylist: false, ct).ConfigureAwait(false);
                    if (p is { IsPlaylist: true, Entries.Count: > 0 } ok)
                        releases[i] = new Release(ok.Title ?? e.Title ?? $"Lançamento {i + 1}", e.Url!, ok.Entries.Count,
                            ok.Entries.Select(t => TrackTagger.NormalizeForCompare(t.Title ?? "", t.Uploader)).ToHashSet(),
                            ok.Thumbs);
                }
                catch (UserFacingException ex)
                {
                    ctx.Log($"[AVISO] Lançamento ignorado (\"{e.Title}\"): {ex.Message}");
                }
                finally
                {
                    gate.Release();
                    ctx.Status($"Analisando a discografia… {Interlocked.Increment(ref probed)}/{listed.Count}");
                }
            })).ConfigureAwait(false);
        }

        var (all, choices) = PlanReleases(releases.OfType<Release>());
        if (all.Count == 0)
            throw new UserFacingException("Não foi possível ler nenhum lançamento desse artista. Tente \"Atualizar yt-dlp\".");
        bool IsRepeatedSingle(Release r) => !choices[all.IndexOf(r)].SuggestedOn;

        List<Release> keep;
        if (_pickReleases is not null)
        {
            ctx.Status("Escolha os lançamentos na janela que abriu…");
            var picked = await _pickReleases(artist, choices).ConfigureAwait(false);
            if (picked is null)
            {
                ctx.Log($"Discografia de {artist}: seleção cancelada.");
                return JobState.Canceled;
            }
            keep = picked.Where(i => i >= 0 && i < all.Count).Distinct().Order().Select(i => all[i]).ToList();
            if (keep.Count == 0)
            {
                ctx.Log($"Discografia de {artist}: nenhum lançamento selecionado.");
                return JobState.Canceled;
            }
        }
        else
        {
            keep = all.Where(r => !IsRepeatedSingle(r)).ToList();
            foreach (var r in all.Where(IsRepeatedSingle))
                ctx.Log($"Single já incluído em um álbum, pulando: \"{r.Title}\"");
        }

        var totalTracks = keep.Sum(r => r.Count);
        ctx.SetTitle($"Discografia: {artist} ({keep.Count} lançamentos, {totalTracks} faixas)");
        ctx.Log($"Discografia de {artist}: baixando {keep.Count} de {all.Count} lançamento(s), {totalTracks} faixa(s).");

        var artistRoot = Path.Combine(_outputRoot, PlatformHelper.SafeFileName(artist, "Artista"));
        PlatformHelper.EnsureDirectory(artistRoot);
        ctx.SetOutput(artistRoot);

        var errors = new List<string>();
        int filesDone = 0, tracksBefore = 0, failedReleases = 0;
        var thumbSet = false;
        for (var i = 0; i < keep.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var r = keep[i];
            var offset = tracksBefore / (double)totalTracks;
            var share = r.Count / (double)totalTracks;
            try
            {
                var res = await RunPlaylistAsync(ctx, tools, r.Url, r.Title, r.Count, artistRoot,
                    forcedAlbumArtist: artist, isAlbum: true, r.Thumbs, f => offset + f * share,
                    $"[{i + 1}/{keep.Count}] {r.Title} — ", errors, ct);
                filesDone += res.Files;
                if (res.Files == 0) failedReleases++;
                if (!thumbSet && res.FirstFile is not null)
                {
                    await TrySetThumbnailAsync(ctx, tools, res.FirstFile, ct);
                    thumbSet = true;
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                failedReleases++;
                errors.Add($"ERROR: {r.Title}: {ex.Message}");
                ctx.Log($"[ERRO] Lançamento \"{r.Title}\" falhou: {ex.Message}");
            }
            tracksBefore += r.Count;
        }

        if (filesDone == 0)
            throw new UserFacingException(ExplainYtDlpError(errors));
        ctx.Log($"Discografia de {artist}: {filesDone} de {totalTracks} faixa(s) em {artistRoot}");
        if (filesDone >= totalTracks && errors.Count == 0)
            return JobState.Done;
        ctx.Log($"[AVISO] {totalTracks - filesDone} faixa(s) não baixada(s) ({failedReleases} lançamento(s) com falha total) — veja os erros acima.");
        return JobState.DoneWithWarnings;
    }

    /// <summary>Display-only: pull the embedded cover out of a finished MP3 for the queue thumbnail (best-effort).</summary>
    /// <summary>
    /// Drops exact duplicate listings and builds the picker rows. A single (≤3 tracks) whose songs are all inside
    /// an album/EP is not suggested. <c>Choices[i]</c> describes <c>All[i]</c>.
    /// </summary>
    internal static (List<Release> All, List<ReleaseChoice> Choices) PlanReleases(IEnumerable<Release> releases)
    {
        var all = new List<Release>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in releases)
            if (seen.Add(r.Title + "|" + string.Join("|", r.Songs.Order())))
                all.Add(r);

        var albumSongs = new HashSet<string>(all.Where(r => r.Count > 3).SelectMany(r => r.Songs));
        bool IsRepeatedSingle(Release r) => r.Count <= 3 && r.Songs.All(albumSongs.Contains);

        var choices = all.Select(r => new ReleaseChoice(
            r.Title,
            r.Count,
            r.Count >= 7 ? "Álbum" : r.Count >= 4 ? "EP" : "Single",
            SuggestedOn: !IsRepeatedSingle(r),
            Note: IsRepeatedSingle(r) ? "já está em um álbum" : null,
            CoverUrl: r.Thumbs.LastOrDefault())) // smallest image is plenty for the list
            .ToList();
        return (all, choices);
    }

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

    internal string ExplainYtDlpError(IEnumerable<string> stderr)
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

/// <summary>One release offered in the discography picker.</summary>
/// <param name="Kind">"Álbum", "EP" or "Single" (by track count).</param>
/// <param name="SuggestedOn">Pre-checked in the picker (false for a single already contained in an album).</param>
/// <param name="CoverUrl">Small cover image for the list (may be null).</param>
public sealed record ReleaseChoice(string Title, int Tracks, string Kind, bool SuggestedOn, string? Note, string? CoverUrl);
