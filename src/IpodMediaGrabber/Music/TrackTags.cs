using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using IpodMediaGrabber.Infrastructure;

namespace IpodMediaGrabber.Music;

/// <summary>What yt-dlp knew about one finished track (written by --print-to-file after the final move).</summary>
internal sealed record TrackInfo(
    int Index,
    string FilePath,
    string RawTitle,
    string? Track,
    IReadOnlyList<string> Artists,
    string? Album,
    string? Uploader,
    double DurationSeconds);

/// <summary>Final tags for one track, after normalization and album grouping.</summary>
internal sealed record ResolvedTags(
    TrackInfo Info,
    string Title,
    IReadOnlyList<string> Artists,
    string? Album)
{
    public string Artist => string.Join(", ", Artists);
    public string PrimaryArtist => Artists[0];
    public string AlbumArtist { get; set; } = "";
    public bool Compilation { get; set; }
}

/// <summary>
/// Makes iTunes/iPod group albums correctly. YouTube lists every featured artist in the track artist
/// ("Mumford &amp; Sons, Chris Stapleton"), and without an Album Artist tag iTunes splits such an album into
/// one album per distinct artist string. This normalizes title/artist and writes a single Album Artist per album
/// (plus the compilation flag for genuinely mixed albums) with a stream-copy ffmpeg pass that keeps audio and cover.
/// </summary>
internal static partial class TrackTagger
{
    public const string VariousArtists = "Various Artists";

    /// <summary>yt-dlp fields we ask for; null/missing ones are simply omitted from the JSON.</summary>
    public const string PrintTemplate =
        "after_move:%(.{id,title,track,artist,artists,album,uploader,channel,duration,playlist_index,filepath})j";

    public static TrackInfo? Parse(string json, int fallbackIndex)
    {
        try
        {
            // The file is appended to; the last non-empty line is the freshest record.
            var line = json.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault();
            if (line is null)
                return null;
            using var doc = JsonDocument.Parse(line);
            var r = doc.RootElement;

            string? Str(string name) =>
                r.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString())
                    ? v.GetString()!.Trim() : null;

            var path = Str("filepath");
            if (path is null)
                return null;

            var artists = new List<string>();
            if (r.TryGetProperty("artists", out var arr) && arr.ValueKind == JsonValueKind.Array)
                artists.AddRange(arr.EnumerateArray()
                    .Where(a => a.ValueKind == JsonValueKind.String)
                    .Select(a => a.GetString()!.Trim())
                    .Where(a => a.Length > 0));
            if (artists.Count == 0 && Str("artist") is { } joined)
                artists.AddRange(SplitArtists(joined));

            var index = r.TryGetProperty("playlist_index", out var pi) && pi.ValueKind == JsonValueKind.Number ? pi.GetInt32() : fallbackIndex;
            var duration = r.TryGetProperty("duration", out var d) && d.ValueKind == JsonValueKind.Number ? d.GetDouble() : 0;

            return new TrackInfo(index, path, Str("title") ?? Path.GetFileNameWithoutExtension(path), Str("track"),
                artists, Str("album"), CleanChannel(Str("channel") ?? Str("uploader")), duration);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Title and artist list for one track, from music metadata when YouTube has it, else from "Artist - Title".</summary>
    public static ResolvedTags Resolve(TrackInfo t)
    {
        if (t.Artists.Count > 0)
        {
            // A label channel sometimes comes first ("Epitaph Records, Architects"); if the video title says
            // "Architects - Song", that artist is the main one.
            var ordered = t.Artists;
            var head = ArtistDashTitleRegex().Match(t.RawTitle);
            if (head.Success && t.Artists.Count > 1)
            {
                var lead = t.Artists.FirstOrDefault(a => string.Equals(a, head.Groups["a"].Value.Trim(), StringComparison.OrdinalIgnoreCase));
                if (lead is not null && !ReferenceEquals(lead, t.Artists[0]))
                    ordered = [lead, .. t.Artists.Where(a => !ReferenceEquals(a, lead))];
            }
            return new ResolvedTags(t, CleanTitle(t.Track ?? StripArtistPrefix(t.RawTitle, t.Artists)), ordered, t.Album);
        }

        // Official/lyric videos carry no music metadata: the title is "Artist[, Guest] - Song (Lyric Video)".
        var m = ArtistDashTitleRegex().Match(t.RawTitle);
        if (m.Success)
        {
            var artistPart = m.Groups["a"].Value.Trim();
            var artists = new List<string>();
            // Prefer the channel name as the main artist so names containing ", " aren't split apart.
            if (t.Uploader is { Length: > 0 } up && artistPart.StartsWith(up, StringComparison.OrdinalIgnoreCase))
            {
                artists.Add(up);
                var rest = artistPart[up.Length..].TrimStart(' ', ',', '&').Trim();
                if (rest.Length > 0)
                    artists.AddRange(SplitArtists(rest));
            }
            else
            {
                artists.AddRange(SplitArtists(artistPart));
            }
            if (artists.Count > 0)
                return new ResolvedTags(t, CleanTitle(m.Groups["t"].Value), artists, t.Album);
        }

        return new ResolvedTags(t, CleanTitle(t.RawTitle), [t.Uploader ?? "Desconhecido"], t.Album);
    }

    /// <summary>
    /// One Album Artist per album. Tracks without their own album fall back to <paramref name="fallbackAlbum"/>
    /// (the playlist title). If one main artist dominates the album it wins; otherwise it's a compilation.
    /// </summary>
    /// <param name="forceAlbum">The link IS an album/release: every track gets <paramref name="fallbackAlbum"/> as its album.</param>
    public static List<ResolvedTags> ResolveAlbum(IEnumerable<TrackInfo> tracks, string? fallbackAlbum, string? forcedAlbumArtist, bool forceAlbum = false)
    {
        var resolved = tracks.Select(t =>
        {
            var r = Resolve(t);
            return fallbackAlbum is not null && (forceAlbum || r.Album is null) ? r with { Album = fallbackAlbum } : r;
        }).ToList();

        foreach (var group in resolved.GroupBy(r => r.Album ?? "", StringComparer.OrdinalIgnoreCase))
        {
            var items = group.ToList();
            if (group.Key.Length == 0)
            {
                // no album at all (single track): the main artist is the album artist
                foreach (var r in items) r.AlbumArtist = forcedAlbumArtist ?? r.PrimaryArtist;
                continue;
            }

            string albumArtist;
            var compilation = false;
            if (forcedAlbumArtist is not null)
            {
                albumArtist = forcedAlbumArtist;
            }
            else
            {
                var top = items.GroupBy(r => r.PrimaryArtist, StringComparer.OrdinalIgnoreCase)
                    .OrderByDescending(g => g.Count()).First();
                if (top.Count() >= items.Count * 0.75)
                    albumArtist = top.First().PrimaryArtist;
                else
                {
                    albumArtist = VariousArtists;
                    compilation = true;
                }
            }
            foreach (var r in items)
            {
                r.AlbumArtist = albumArtist;
                r.Compilation = compilation;
            }
        }
        return resolved;
    }

    /// <summary>
    /// Rewrites the ID3 tags in place (stream copy: the audio is untouched). With <paramref name="coverJpg"/>
    /// the embedded picture is replaced by that album cover; otherwise the existing one is kept.
    /// </summary>
    public static async Task<bool> RetagAsync(string ffmpegDir, ResolvedTags tags, string? coverJpg, CancellationToken ct)
    {
        var path = tags.Info.FilePath;
        if (!File.Exists(path))
            return false;
        var ffmpeg = Path.Combine(ffmpegDir, PlatformHelper.ExeName("ffmpeg"));
        var tmp = path + ".retag.tmp";

        var args = new List<string> { "-v", "error", "-y", "-i", path };
        args.AddRange(CoverArgs(coverJpg));
        args.AddRange(
        [
            "-c", "copy", "-id3v2_version", "3",
            "-metadata", $"title={tags.Title}",
            "-metadata", $"artist={tags.Artist}",
            "-metadata", $"album_artist={tags.AlbumArtist}",
            // the YouTube description/link only bloats the tag and shows up as junk in iTunes
            "-metadata", "description=", "-metadata", "synopsis=", "-metadata", "purl=", "-metadata", "comment=",
        ]);
        if (tags.Album is not null)
            args.AddRange(["-metadata", $"album={tags.Album}"]);
        args.AddRange(["-metadata", tags.Compilation ? "compilation=1" : "compilation="]);
        args.AddRange(["-f", "mp3", tmp]);
        return await RunReplaceAsync(ffmpeg, args, tmp, path, ct).ConfigureAwait(false);
    }

    /// <summary>Replaces only the embedded cover of an existing MP3 (all other tags and the audio are kept).</summary>
    public static async Task<bool> ReplaceCoverAsync(string ffmpegDir, string mp3Path, string coverJpg, CancellationToken ct)
    {
        if (!File.Exists(mp3Path) || !File.Exists(coverJpg))
            return false;
        var ffmpeg = Path.Combine(ffmpegDir, PlatformHelper.ExeName("ffmpeg"));
        var tmp = mp3Path + ".retag.tmp";
        var args = new List<string> { "-v", "error", "-y", "-i", mp3Path };
        args.AddRange(CoverArgs(coverJpg));
        args.AddRange(["-map_metadata", "0", "-c", "copy", "-id3v2_version", "3", "-f", "mp3", tmp]);
        return await RunReplaceAsync(ffmpeg, args, tmp, mp3Path, ct).ConfigureAwait(false);
    }

    // input #1 = new cover (front cover picture), or keep every stream of input #0
    private static List<string> CoverArgs(string? coverJpg) => coverJpg is not null && File.Exists(coverJpg)
        ? ["-i", coverJpg, "-map", "0:a", "-map", "1:v",
           "-disposition:v:0", "attached_pic", "-metadata:s:v:0", "title=Album cover", "-metadata:s:v:0", "comment=Cover (front)"]
        : ["-map", "0"];

    private static async Task<bool> RunReplaceAsync(string ffmpeg, List<string> args, string tmp, string path, CancellationToken ct)
    {
        try
        {
            var (code, _, _) = await ProcessRunner.CaptureAsync(ffmpeg, args, ct).ConfigureAwait(false);
            if (code != 0 || !File.Exists(tmp) || new FileInfo(tmp).Length == 0)
                return false;
            File.Move(tmp, path, overwrite: true);
            return true;
        }
        finally
        {
            Http.TryDelete(tmp);
        }
    }

    /// <summary>
    /// Downloads the album's own cover (YouTube Music album art, largest first) and normalizes it to a square
    /// high-quality JPEG in the cache. Returns its path, or null if none of the URLs worked (caller keeps the
    /// per-track video thumbnail). Caller deletes the file.
    /// </summary>
    public static async Task<string?> DownloadAlbumCoverAsync(IEnumerable<string> urlsLargestFirst, string ffmpegDir, CancellationToken ct)
    {
        var ffmpeg = Path.Combine(ffmpegDir, PlatformHelper.ExeName("ffmpeg"));
        foreach (var url in urlsLargestFirst)
        {
            var raw = Path.Combine(AppPaths.CacheDir, $"cover-{Guid.NewGuid():N}.img");
            var jpg = Path.Combine(AppPaths.CacheDir, $"cover-{Guid.NewGuid():N}.jpg");
            try
            {
                var bytes = await Http.GetBytesSecureAsync(url, ct).ConfigureAwait(false);
                if (bytes.Length < 4096)
                    continue; // placeholder / error image
                await File.WriteAllBytesAsync(raw, bytes, ct).ConfigureAwait(false);
                var (code, _, _) = await ProcessRunner.CaptureAsync(ffmpeg,
                [
                    "-v", "error", "-y", "-i", raw, "-frames:v", "1",
                    "-vf", "crop='min(iw,ih)':'min(iw,ih)'", "-c:v", "mjpeg", "-qmin", "1", "-q:v", "1", jpg,
                ], ct).ConfigureAwait(false);
                if (code == 0 && File.Exists(jpg) && new FileInfo(jpg).Length > 0)
                    return jpg;
                Http.TryDelete(jpg);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception)
            {
                Http.TryDelete(jpg); // 404, network, bad image: try the next size
            }
            finally
            {
                Http.TryDelete(raw);
            }
        }
        return null;
    }

    /// <summary>Extended M3U (UTF-8) in playlist order, importable in iTunes via Arquivo → Biblioteca → Importar Playlist.</summary>
    public static string WritePlaylist(string folder, string playlistTitle, IEnumerable<ResolvedTags> tracksInOrder)
    {
        var path = Path.Combine(folder, PlatformHelper.SafeFileName(playlistTitle, "Playlist") + ".m3u8");
        var sb = new StringBuilder();
        sb.Append("#EXTM3U\r\n");
        foreach (var t in tracksInOrder)
        {
            if (!File.Exists(t.Info.FilePath))
                continue;
            var seconds = ((int)Math.Round(t.Info.DurationSeconds)).ToString(CultureInfo.InvariantCulture);
            sb.Append("#EXTINF:").Append(seconds).Append(',').Append(t.Artist).Append(" - ").Append(t.Title).Append("\r\n");
            sb.Append(Path.GetFullPath(t.Info.FilePath)).Append("\r\n");
        }
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        return path;
    }

    /// <summary>Song name without video noise, lower-cased — used to spot singles already contained in an album.</summary>
    public static string NormalizeForCompare(string rawTitle, string? uploader)
    {
        var info = new TrackInfo(0, "", rawTitle, null, [], null, CleanChannel(uploader), 0);
        var title = Resolve(info).Title;
        return NonWordRegex().Replace(title.ToLowerInvariant(), " ").Trim();
    }

    public static string? CleanChannel(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return null;
        var n = name.Trim();
        if (n.EndsWith(" - Topic", StringComparison.Ordinal))
            n = n[..^" - Topic".Length].Trim();
        return n.Length == 0 ? null : n;
    }

    private static IEnumerable<string> SplitArtists(string joined) =>
        joined.Split(", ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static string StripArtistPrefix(string rawTitle, IReadOnlyList<string> artists)
    {
        var m = ArtistDashTitleRegex().Match(rawTitle);
        return m.Success && artists.Any(a => m.Groups["a"].Value.Contains(a, StringComparison.OrdinalIgnoreCase))
            ? m.Groups["t"].Value
            : rawTitle;
    }

    private static string CleanTitle(string title)
    {
        var cleaned = VideoNoiseRegex().Replace(title, "").Trim();
        if (cleaned.Length == 0)
            cleaned = title.Trim();
        // "Artist and National Geographic Present: Song" → Song
        if (PresentsPrefixRegex().Match(cleaned) is { Success: true } pm && pm.Groups["t"].Value.Trim().Length > 0)
            cleaned = pm.Groups["t"].Value.Trim();
        // Artist - "Song" → Song
        if (cleaned.Length > 2 && cleaned[0] is '"' or '“' && cleaned[^1] is '"' or '”' && cleaned.IndexOfAny(['"', '“', '”'], 1) == cleaned.Length - 1)
            cleaned = cleaned[1..^1].Trim();
        return cleaned;
    }

    [GeneratedRegex(@"^(?<a>.+?)\s+[-–—]\s+(?<t>.+)$")]
    private static partial Regex ArtistDashTitleRegex();

    // "(Lyric Video)", "[Official Music Video]", "(Official Audio)", "(Visualizer)", "(Audio)", "(Official)" …
    [GeneratedRegex(@"\s*[\(\[]\s*(?:official(?:\s+(?:music|lyrics?|hd|4k))?(?:\s+(?:video|audio|visuali[sz]er))?|lyrics?(?:\s+video)?|(?:music\s+)?video|audio|visuali[sz]er)\s*[\)\]]", RegexOptions.IgnoreCase)]
    private static partial Regex VideoNoiseRegex();

    [GeneratedRegex(@"^.{2,80}?\bpresents?\s*[:：]\s*(?<t>.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex PresentsPrefixRegex();

    [GeneratedRegex(@"[^\p{L}\p{N}]+")]
    private static partial Regex NonWordRegex();
}
