using IpodMediaGrabber.Audible;
using Xunit;
using ApiChapter = AudibleApi.Common.Chapter;

namespace IpodMediaGrabber.Tests;

public class AudiobookTests
{
    private static ApiChapter Ch(string title, long startMs, long lengthMs, params ApiChapter[] children) => new()
    {
        Title = title,
        StartOffsetMs = startMs,
        StartOffsetSec = startMs / 1000,
        LengthMs = lengthMs,
        Chapters = children.Length > 0 ? children : null,
    };

    [Fact]
    public void Flatten_keeps_flat_chapters_unchanged()
    {
        var flat = AudibleBookJob.Flatten([Ch("Intro", 0, 60_000), Ch("Chapter 1", 60_000, 600_000)], ": ");
        Assert.Equal(["Intro", "Chapter 1"], flat.Select(c => c.Title));
    }

    [Fact]
    public void Flatten_folds_a_short_part_header_into_its_first_child()
    {
        var part = Ch("Part 1", 0, 3_000,
            Ch("Chapter 1", 3_000, 500_000),
            Ch("Chapter 2", 503_000, 400_000));

        var flat = AudibleBookJob.Flatten([part], ": ");

        Assert.Equal(["Part 1: Chapter 1", "Part 1: Chapter 2"], flat.Select(c => c.Title));
        Assert.Equal(0, flat[0].StartOffsetMs);
        Assert.Equal(503_000, flat[0].LengthMs);
        Assert.Equal(503_000, flat[1].StartOffsetMs);
    }

    [Fact]
    public void Flatten_keeps_a_long_parent_as_its_own_chapter_and_nests_titles()
    {
        var book = Ch("Book One", 0, 120_000,
            Ch("Part A", 120_000, 2_000,
                Ch("Ch 1", 122_000, 300_000)));

        var flat = AudibleBookJob.Flatten([book], ": ");

        Assert.Equal(["Book One", "Book One: Part A: Ch 1"], flat.Select(c => c.Title));
        Assert.Equal(120_000, flat[1].StartOffsetMs);
        Assert.Equal(302_000, flat[1].LengthMs);
    }

    [Fact]
    public void UniquePath_appends_a_counter_when_the_book_already_exists()
    {
        var dir = Directory.CreateTempSubdirectory("imgtest-").FullName;
        try
        {
            var p = Path.Combine(dir, "Book.m4b");
            Assert.Equal(p, AudibleBookJob.UniquePath(p));
            File.WriteAllText(p, "");
            Assert.Equal(Path.Combine(dir, "Book (2).m4b"), AudibleBookJob.UniquePath(p));
            File.WriteAllText(Path.Combine(dir, "Book (2).m4b"), "");
            Assert.Equal(Path.Combine(dir, "Book (3).m4b"), AudibleBookJob.UniquePath(p));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
