using System.Text;
using IpodMediaGrabber.Music;
using Xunit;

namespace IpodMediaGrabber.Tests;

public class TrackTaggerTests
{
    private static TrackInfo Info(string rawTitle, string? uploader = null, string? album = null, string? track = null,
        string[]? artists = null, int index = 1, string path = "x.mp3", double duration = 0) =>
        new(index, path, rawTitle, track, artists ?? [], album, uploader, duration);

    // ---------- Parse ----------

    [Fact]
    public void Parse_reads_music_metadata_and_cleans_topic_channel()
    {
        const string json = """{"title":"Song","track":"Song","artists":["Mumford & Sons"," Chris Stapleton "],"album":"Delta","channel":"Mumford & Sons - Topic","duration":201.4,"playlist_index":3,"filepath":"C:/m/03 - Song.mp3"}""";
        var t = TrackTagger.Parse(json, fallbackIndex: 9)!;

        Assert.Equal(3, t.Index);
        Assert.Equal("C:/m/03 - Song.mp3", t.FilePath);
        Assert.Equal(["Mumford & Sons", "Chris Stapleton"], t.Artists);
        Assert.Equal("Delta", t.Album);
        Assert.Equal("Mumford & Sons", t.Uploader);
        Assert.Equal(201.4, t.DurationSeconds);
    }

    [Fact]
    public void Parse_uses_last_line_fallback_index_and_comma_joined_artist()
    {
        var json = "{\"title\":\"Old\",\"filepath\":\"a.mp3\"}\n{\"title\":\"New\",\"artist\":\"A, B\",\"uploader\":\"Chan\",\"filepath\":\"b.mp3\"}\n";
        var t = TrackTagger.Parse(json, fallbackIndex: 7)!;

        Assert.Equal("New", t.RawTitle);
        Assert.Equal(7, t.Index);
        Assert.Equal(["A", "B"], t.Artists);
        Assert.Equal("Chan", t.Uploader);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("{\"title\":\"no file path\"}")]
    public void Parse_returns_null_for_unusable_input(string json) =>
        Assert.Null(TrackTagger.Parse(json, 1));

    [Fact]
    public void Parse_falls_back_to_file_name_for_title()
    {
        var t = TrackTagger.Parse("{\"filepath\":\"/music/My Song.mp3\"}", 1)!;
        Assert.Equal("My Song", t.RawTitle);
    }

    // ---------- Resolve / title cleaning ----------

    [Theory]
    [InlineData("Song (Official Video)", "Song")]
    [InlineData("Song [Official Music Video]", "Song")]
    [InlineData("Song (Lyric Video)", "Song")]
    [InlineData("Song (Official Audio)", "Song")]
    [InlineData("Song (Visualizer)", "Song")]
    [InlineData("\"Song\"", "Song")]
    [InlineData("Artist and National Geographic Present: Song", "Song")]
    [InlineData("Song (Live at Wembley)", "Song (Live at Wembley)")]
    [InlineData("(Official Video)", "(Official Video)")] // never cleaned down to nothing
    public void Resolve_cleans_video_noise_from_titles(string raw, string expected)
    {
        var r = TrackTagger.Resolve(Info(raw, uploader: "Chan"));
        Assert.Equal(expected, r.Title);
    }

    [Fact]
    public void Resolve_without_metadata_splits_artist_dash_title_and_keeps_channel_as_main_artist()
    {
        var r = TrackTagger.Resolve(Info("Mumford & Sons, Chris Stapleton - Rushmere (Lyric Video)", uploader: "Mumford & Sons"));

        Assert.Equal("Rushmere", r.Title);
        Assert.Equal(["Mumford & Sons", "Chris Stapleton"], r.Artists);
        Assert.Equal("Mumford & Sons, Chris Stapleton", r.Artist);
    }

    [Fact]
    public void Resolve_does_not_split_a_channel_name_that_contains_a_comma()
    {
        var r = TrackTagger.Resolve(Info("Crosby, Stills & Nash - Helplessly Hoping", uploader: "Crosby, Stills & Nash"));
        Assert.Equal(["Crosby, Stills & Nash"], r.Artists);
        Assert.Equal("Helplessly Hoping", r.Title);
    }

    [Fact]
    public void Resolve_with_metadata_moves_the_artist_named_in_the_title_to_the_front()
    {
        var r = TrackTagger.Resolve(Info("Architects - Animals", artists: ["Epitaph Records", "Architects"]));
        Assert.Equal(["Architects", "Epitaph Records"], r.Artists);
        Assert.Equal("Animals", r.Title);
    }

    [Fact]
    public void Resolve_prefers_the_music_track_field()
    {
        var r = TrackTagger.Resolve(Info("Whatever - Video Title", track: "Real Track", artists: ["X"]));
        Assert.Equal("Real Track", r.Title);
    }

    [Fact]
    public void Resolve_falls_back_to_uploader_then_unknown()
    {
        Assert.Equal(["Chan"], TrackTagger.Resolve(Info("Just a title", uploader: "Chan")).Artists);
        Assert.Equal(["Desconhecido"], TrackTagger.Resolve(Info("Just a title")).Artists);
    }

    // ---------- ResolveAlbum ----------

    [Fact]
    public void ResolveAlbum_dominant_artist_becomes_album_artist_for_every_track()
    {
        var tracks = new[]
        {
            Info("a", album: "Delta", artists: ["Mumford & Sons"]),
            Info("b", album: "Delta", artists: ["Mumford & Sons"]),
            Info("c", album: "Delta", artists: ["Mumford & Sons", "Guest"]),
            Info("d", album: "Delta", artists: ["Mumford & Sons"]),
        };
        var r = TrackTagger.ResolveAlbum(tracks, fallbackAlbum: null, forcedAlbumArtist: null);

        Assert.All(r, t => Assert.Equal("Mumford & Sons", t.AlbumArtist));
        Assert.All(r, t => Assert.False(t.Compilation));
    }

    [Fact]
    public void ResolveAlbum_mixed_playlist_becomes_a_compilation_named_after_the_playlist()
    {
        var tracks = new[]
        {
            Info("A - one", uploader: "A"), Info("B - two", uploader: "B"),
            Info("C - three", uploader: "C"), Info("D - four", uploader: "D"),
        };
        var r = TrackTagger.ResolveAlbum(tracks, fallbackAlbum: "metalcore meltdown", forcedAlbumArtist: null);

        Assert.All(r, t =>
        {
            Assert.Equal("metalcore meltdown", t.Album);
            Assert.Equal(TrackTagger.VariousArtists, t.AlbumArtist);
            Assert.True(t.Compilation);
        });
    }

    [Fact]
    public void ResolveAlbum_forced_album_and_artist_win_for_discography()
    {
        var tracks = new[]
        {
            Info("x", album: "Some Other Album", artists: ["Guest"]),
            Info("y", artists: ["Band"]),
        };
        var r = TrackTagger.ResolveAlbum(tracks, fallbackAlbum: "Babel", forcedAlbumArtist: "Band", forceAlbum: true);

        Assert.All(r, t =>
        {
            Assert.Equal("Babel", t.Album);
            Assert.Equal("Band", t.AlbumArtist);
            Assert.False(t.Compilation);
        });
    }

    [Fact]
    public void ResolveAlbum_keeps_own_album_when_not_forced()
    {
        var r = TrackTagger.ResolveAlbum([Info("x", album: "Real Album", artists: ["A"])], fallbackAlbum: "Playlist", forcedAlbumArtist: null);
        Assert.Equal("Real Album", r[0].Album);
    }

    [Fact]
    public void ResolveAlbum_single_without_album_uses_primary_artist()
    {
        var r = TrackTagger.ResolveAlbum([Info("A, B - Song", uploader: "A")], fallbackAlbum: null, forcedAlbumArtist: null);
        Assert.Null(r[0].Album);
        Assert.Equal("A", r[0].AlbumArtist);
    }

    // ---------- Compare / channel ----------

    [Fact]
    public void NormalizeForCompare_matches_a_video_single_with_the_album_track()
    {
        var single = TrackTagger.NormalizeForCompare("Mumford & Sons - Guiding Light (Official Video)", "Mumford & Sons");
        var album = TrackTagger.NormalizeForCompare("Guiding Light", "Mumford & Sons - Topic");
        Assert.Equal(album, single);
        Assert.Equal("guiding light", single);
    }

    [Theory]
    [InlineData("Artist - Topic", "Artist")]
    [InlineData("  Artist  ", "Artist")]
    [InlineData("Artist", "Artist")]
    [InlineData("   ", null)]
    [InlineData(null, null)]
    public void CleanChannel_strips_topic_suffix(string? input, string? expected) =>
        Assert.Equal(expected, TrackTagger.CleanChannel(input));

    // ---------- WritePlaylist ----------

    [Fact]
    public void WritePlaylist_writes_extended_m3u_in_order_with_bom_and_crlf_skipping_missing_files()
    {
        var dir = Directory.CreateTempSubdirectory("imgtest-").FullName;
        try
        {
            var f1 = Path.Combine(dir, "01 - a.mp3");
            var f2 = Path.Combine(dir, "02 - b.mp3");
            File.WriteAllText(f1, "");
            File.WriteAllText(f2, "");
            var tracks = TrackTagger.ResolveAlbum(
            [
                Info("A - Zebra", uploader: "A", path: f2, duration: 61.6, index: 2),
                Info("B - Missing", uploader: "B", path: Path.Combine(dir, "gone.mp3"), index: 3),
                Info("C - Apple", uploader: "C", path: f1, duration: 10.2, index: 1),
            ], "Mix", null);

            var path = TrackTagger.WritePlaylist(dir, "My: Mix?", tracks);

            Assert.Equal("My_ Mix_.m3u8", Path.GetFileName(path));
            var bytes = File.ReadAllBytes(path);
            Assert.Equal([0xEF, 0xBB, 0xBF], bytes[..3]);
            var text = Encoding.UTF8.GetString(bytes[3..]);
            Assert.Equal(
                $"#EXTM3U\r\n#EXTINF:62,A - Zebra\r\n{Path.GetFullPath(f2)}\r\n#EXTINF:10,C - Apple\r\n{Path.GetFullPath(f1)}\r\n",
                text);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
