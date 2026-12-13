using IpodMediaGrabber.Music;
using Xunit;

namespace IpodMediaGrabber.Tests;

public class MusicJobTests
{
    [Theory]
    [InlineData("https://www.youtube.com/@MumfordandSons", "https://www.youtube.com/@MumfordandSons/releases")]
    [InlineData("https://www.youtube.com/@MumfordandSons/videos", "https://www.youtube.com/@MumfordandSons/releases")]
    [InlineData("https://music.youtube.com/channel/UCabc123", "https://www.youtube.com/channel/UCabc123/releases")]
    [InlineData("https://www.youtube.com/channel/UCabc123/featured", "https://www.youtube.com/channel/UCabc123/releases")]
    [InlineData("https://www.youtube.com/c/SomeArtist", "https://www.youtube.com/c/SomeArtist/releases")]
    [InlineData("https://www.youtube.com/user/oldname", "https://www.youtube.com/user/oldname/releases")]
    [InlineData("https://music.youtube.com/browse/UCabc123", "https://www.youtube.com/channel/UCabc123/releases")]
    [InlineData("https://www.youtube.com/watch?v=abc", null)]
    [InlineData("https://music.youtube.com/playlist?list=OLAK5uy_x", null)]
    [InlineData("https://music.youtube.com/browse/MPREb_album", null)]
    [InlineData("https://youtu.be/abc", null)]
    [InlineData("https://example.com/@someone", null)]
    [InlineData("https://www.youtube.com/@", null)]
    public void ArtistReleasesUrl_detects_artist_links(string url, string? expected) =>
        Assert.Equal(expected, MusicJob.ArtistReleasesUrl(new Uri(url)));

    [Theory]
    [InlineData("https://www.youtube.com/watch?v=abc&list=PL1", true)]
    [InlineData("https://youtu.be/abc", true)]
    [InlineData("https://www.youtube.com/shorts/abc", true)]
    [InlineData("https://www.youtube.com/playlist?list=PL1", false)]
    [InlineData("https://music.youtube.com/playlist?list=OLAK5uy_x", false)]
    public void PrefersSingleItem_only_for_song_links(string url, bool expected) =>
        Assert.Equal(expected, MusicJob.PrefersSingleItem(new Uri(url)));

    [Theory]
    [InlineData("https://www.youtube.com/watch?v=abc", true)]
    [InlineData("  http://youtu.be/abc  ", true)]
    [InlineData("youtube.com/watch?v=abc", false)]
    [InlineData("ftp://youtube.com/x", false)]
    [InlineData("https://localhost/x", false)]
    [InlineData("", false)]
    public void ValidateUrl_accepts_only_full_http_links(string url, bool ok) =>
        Assert.Equal(ok, MusicJob.ValidateUrl(url) is null);

    // ---------- probe parsing ----------

    [Fact]
    public void ParseProbe_reads_playlist_entries_and_sorts_https_thumbnails_largest_first()
    {
        const string json = """
        {"_type":"playlist","id":"OLAK5uy_abc","title":"Delta",
         "entries":[{"title":"42","channel":"Mumford & Sons - Topic","url":"https://y/1"},{"title":"Guiding Light","uploader":"U","url":"https://y/2"}],
         "thumbnails":[{"url":"https://i/s.jpg","width":120},{"url":"http://i/insecure.jpg","width":9999},{"url":"https://i/l.jpg","width":640},{"url":"https://i/l.jpg","width":640},{"url":"https://i/nowidth.jpg"}]}
        """;
        var p = MusicJob.ParseProbe(json)!;

        Assert.True(p.IsPlaylist);
        Assert.Equal("OLAK5uy_abc", p.Id);
        Assert.Equal("Delta", p.Title);
        Assert.Equal(2, p.Entries.Count);
        Assert.Equal("Mumford & Sons - Topic", p.Entries[0].Uploader);
        Assert.Equal("U", p.Entries[1].Uploader);
        Assert.Equal(["https://i/l.jpg", "https://i/s.jpg", "https://i/nowidth.jpg"], p.Thumbs);
    }

    [Fact]
    public void ParseProbe_releases_tab_reports_the_artist_name()
    {
        var p = MusicJob.ParseProbe("""{"_type":"playlist","title":"Mumford & Sons - Releases","channel":"Mumford & Sons","entries":[]}""")!;
        Assert.Equal("Mumford & Sons", p.Title);
    }

    [Fact]
    public void ParseProbe_single_video_is_not_a_playlist()
    {
        var p = MusicJob.ParseProbe("""{"_type":"video","id":"abc","title":"Song","thumbnails":[{"url":"https://i/x.jpg"}]}""")!;
        Assert.False(p.IsPlaylist);
        Assert.Empty(p.Entries);
        Assert.Empty(p.Thumbs);
    }

    [Fact]
    public void ParseProbe_returns_null_for_garbage() =>
        Assert.Null(MusicJob.ParseProbe("WARNING: something\n{oops"));

    // ---------- discography planning ----------

    private static MusicJob.Release Rel(string title, string[] songs, params string[] thumbsLargestFirst) =>
        new(title, "https://y/" + title, songs.Length, songs.ToHashSet(), thumbsLargestFirst.ToList());

    [Fact]
    public void PlanReleases_classifies_dedupes_and_unticks_singles_already_on_an_album()
    {
        var album = Rel("Delta", ["42", "guiding light", "woman", "beloved", "the wild", "october skies", "slip away"], "https://big", "https://small");
        var ep = Rel("Johannesburg", ["fool you ve landed", "wona", "ngamila", "there will be time"]);
        var repeatedSingle = Rel("Guiding Light", ["guiding light"]);
        var newSingle = Rel("Rushmere", ["rushmere"]);
        var duplicate = Rel("Delta", ["slip away", "october skies", "the wild", "beloved", "woman", "guiding light", "42"]);

        var (all, choices) = MusicJob.PlanReleases([album, ep, repeatedSingle, newSingle, duplicate]);

        Assert.Equal(["Delta", "Johannesburg", "Guiding Light", "Rushmere"], all.Select(r => r.Title));
        Assert.Equal(["Álbum", "EP", "Single", "Single"], choices.Select(c => c.Kind));
        Assert.Equal([true, true, false, true], choices.Select(c => c.SuggestedOn));
        Assert.Equal("já está em um álbum", choices[2].Note);
        Assert.Null(choices[3].Note);
        Assert.Equal("https://small", choices[0].CoverUrl);
        Assert.Null(choices[1].CoverUrl);
    }

    [Fact]
    public void PlanReleases_single_with_a_new_song_stays_ticked()
    {
        var album = Rel("A", ["a", "b", "c", "d"]);
        var single = Rel("S", ["a", "new one"]);
        var (_, choices) = MusicJob.PlanReleases([album, single]);
        Assert.True(choices[1].SuggestedOn);
    }

    [Fact]
    public void PlanReleases_empty_input() =>
        Assert.Empty(MusicJob.PlanReleases([]).All);

    // ---------- error messages ----------

    [Theory]
    [InlineData("ERROR: Unsupported URL: https://x", "URL inválida")]
    [InlineData("ERROR: Unable to download webpage: getaddrinfo failed", "Falha de rede")]
    [InlineData("ERROR: Sign in to confirm your age", "exige login")]
    [InlineData("ERROR: [youtube] abc: Video unavailable", "indisponível")]
    [InlineData("ERROR: unable to download video data: HTTP Error 403: Forbidden", "Atualizar yt-dlp")]
    [InlineData("ERROR: could not find firefox cookies database", "cookies do firefox")]
    [InlineData("ERROR: something new", "yt-dlp falhou: ERROR: something new")]
    public void ExplainYtDlpError_maps_errors_to_friendly_messages(string stderr, string expectedFragment)
    {
        var job = new MusicJob("https://www.youtube.com/watch?v=abc", Path.GetTempPath(), "firefox");
        var msg = job.ExplainYtDlpError(["[youtube] Extracting URL", stderr]);
        Assert.Contains(expectedFragment, msg);
    }
}
