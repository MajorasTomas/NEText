using System.Net;
using NEText.Api.LinkPreviews;

namespace NEText.Api.Tests;

public class LinkParsingTests
{
    [Theory]
    [InlineData("see https://example.com/page.", "https://example.com/page")]
    [InlineData("(https://en.wikipedia.org/wiki/C_(language))", "https://en.wikipedia.org/wiki/C_(language)")]
    [InlineData("first http://a.example/x, then https://b.example", "http://a.example/x")]
    [InlineData("HTTPS://EXAMPLE.COM/A?b=1&c=2!", "https://example.com/A?b=1&c=2")]
    public void Finds_the_first_link(string text, string expected)
    {
        Assert.Equal(expected, Links.FindFirstUrl(text)?.AbsoluteUri);
    }

    [Theory]
    [InlineData("no links here")]
    [InlineData("ftp://example.com/file")]
    [InlineData("javascript:alert(1)")]
    [InlineData("")]
    [InlineData(null)]
    public void Ignores_text_without_web_links(string? text)
    {
        Assert.Null(Links.FindFirstUrl(text));
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("10.1.2.3")]
    [InlineData("172.20.0.5")]
    [InlineData("192.168.1.10")]
    [InlineData("169.254.169.254")]
    [InlineData("100.64.0.1")]
    [InlineData("0.0.0.0")]
    [InlineData("224.0.0.1")]
    [InlineData("::1")]
    [InlineData("::")]
    [InlineData("fe80::1")]
    [InlineData("fd00::1")]
    [InlineData("::ffff:127.0.0.1")]
    [InlineData("::ffff:10.0.0.1")]
    [InlineData("64:ff9b::a00:1")]
    [InlineData("2002:a00:1::")]
    public void Private_and_local_addresses_are_blocked(string address)
    {
        Assert.False(PublicAddress.IsPublic(IPAddress.Parse(address)));
    }

    [Theory]
    [InlineData("93.184.215.14")]
    [InlineData("8.8.8.8")]
    [InlineData("172.32.0.1")]
    [InlineData("2606:4700:4700::1111")]
    [InlineData("::ffff:8.8.8.8")]
    public void Public_addresses_are_allowed(string address)
    {
        Assert.True(PublicAddress.IsPublic(IPAddress.Parse(address)));
    }

    [Fact]
    public void Open_graph_tags_are_preferred()
    {
        const string html = """
            <html><head>
            <title>Fallback title</title>
            <meta name="description" content="plain description">
            <meta content="Big &amp; bold   news" property="og:title" />
            <meta property='og:description' content='The full story'>
            <meta property="og:site_name" content="Daily Paper">
            <meta property="og:image" content="/images/cover.jpg">
            </head></html>
            """;

        var metadata = LinkMetadataParser.Parse(html, new Uri("https://news.example/story/1"))!;

        Assert.Equal("Big & bold news", metadata.Title);
        Assert.Equal("The full story", metadata.Description);
        Assert.Equal("Daily Paper", metadata.SiteName);
        Assert.Equal("https://news.example/images/cover.jpg", metadata.ImageUrl!.AbsoluteUri);
    }

    [Fact]
    public void Falls_back_to_the_title_tag_and_host()
    {
        var metadata = LinkMetadataParser.Parse("<title>\n  Just a page\n</title><meta name=description content=hello>",
            new Uri("https://plain.example/"))!;

        Assert.Equal("Just a page", metadata.Title);
        Assert.Equal("hello", metadata.Description);
        Assert.Equal("plain.example", metadata.SiteName);
        Assert.Null(metadata.ImageUrl);
    }

    [Fact]
    public void Pages_without_a_title_have_no_preview_and_unsafe_images_are_dropped()
    {
        Assert.Null(LinkMetadataParser.Parse("<p>nothing</p>", new Uri("https://x.example/")));

        var metadata = LinkMetadataParser.Parse(
            "<meta property=og:title content=Hi><meta property=og:image content=\"javascript:alert(1)\">", new Uri("https://x.example/"))!;
        Assert.Null(metadata.ImageUrl);
    }

    [Theory]
    [InlineData("http://127.0.0.1:9/")]
    [InlineData("http://localhost:9/")]
    [InlineData("http://[::1]:9/")]
    public async Task The_real_fetcher_refuses_to_connect_to_local_addresses(string url)
    {
        using var fetcher = new HttpLinkPreviewFetcher();

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => fetcher.FetchPageAsync(new Uri(url), CancellationToken.None));

        Assert.Contains("private or local", error.Message + error.InnerException?.Message);
    }
}
