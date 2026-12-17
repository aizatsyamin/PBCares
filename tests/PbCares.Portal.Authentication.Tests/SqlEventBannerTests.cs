using PbCares.Portal.Presentation;
using PbCares.Portal.Services;
using Xunit;

namespace PbCares.Portal.Authentication.Tests;

public class SqlEventBannerTests
{
    [Theory]
    [InlineData("image/png", "AQID")]
    [InlineData("image/jpeg", "AQID")]
    public void Decodes_database_banner(string mime, string base64)
    {
        var banner = SqlEventService.ParseBanner(mime, base64);

        Assert.NotNull(banner);
        Assert.Equal(mime, banner.Value.MimeType);
        Assert.Equal(new byte[] { 1, 2, 3 }, banner.Value.Content);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("image/png", null)]
    [InlineData(null, "AQID")]
    [InlineData("image/png", "not-base64")]
    [InlineData("text/html", "AQID")]
    [InlineData("image/svg+xml", "AQID")]
    public void Rejects_missing_invalid_or_unsupported_banner(string? mime, string? base64)
    {
        var banner = SqlEventService.ParseBanner(mime, base64);

        Assert.Null(banner);
    }

    [Fact]
    public void Missing_banner_url_uses_category_image()
    {
        Assert.Equal("/img/categories/health.svg", Fmt.EventImage(null, "health"));
    }
}
