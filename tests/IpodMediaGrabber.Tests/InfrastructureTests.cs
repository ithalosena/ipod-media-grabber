using IpodMediaGrabber.Infrastructure;
using Xunit;

namespace IpodMediaGrabber.Tests;

public class InfrastructureTests
{
    [Theory]
    [InlineData("AC/DC: Back in Black?", "AC_DC_ Back in Black_")]
    [InlineData("  Title...  ", "Title")]
    [InlineData("CON", "_CON")]
    [InlineData("nul.txt", "_nul.txt")]
    [InlineData("Console", "Console")]
    [InlineData("a\tb", "a_b")]
    [InlineData("", "Sem título")]
    [InlineData("   ", "Sem título")]
    [InlineData(null, "Sem título")]
    [InlineData("...", "Sem título")]
    public void SafeFileName_is_safe_on_every_os_and_on_ipods(string? input, string expected) =>
        Assert.Equal(expected, PlatformHelper.SafeFileName(input));

    [Fact]
    public void SafeFileName_truncates_long_names_and_uses_custom_fallback()
    {
        Assert.Equal(120, PlatformHelper.SafeFileName(new string('x', 300)).Length);
        Assert.Equal("book", PlatformHelper.SafeFileName(null, "book"));
    }

    [Theory]
    [InlineData("https://www.amazon.com/ap/maplanding?openid.oa2.authorization_code=SECRETCODE&x=1", "SECRETCODE")]
    [InlineData("token Atna|EwICIabcdef123 used", "EwICIabcdef123")]
    [InlineData("{\"refresh_token\": \"Atnr|zzz\", \"other\": 1}", "zzz")]
    [InlineData("password=hunter2", "hunter2")]
    public void Scrub_redacts_secrets_from_logs(string line, string secret)
    {
        var scrubbed = AppLog.Scrub(line);
        Assert.DoesNotContain(secret, scrubbed);
        Assert.Contains("<redigido>", scrubbed);
    }

    [Fact]
    public void Scrub_leaves_normal_lines_alone()
    {
        const string line = "[download] 42.0% of 8.21MiB at 2.1MiB/s";
        Assert.Equal(line, AppLog.Scrub(line));
    }
}
