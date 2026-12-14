using System.Net;
using System.Text.RegularExpressions;

namespace NEText.Api.LinkPreviews;

public record LinkMetadata(string Title, string? Description, string? SiteName, Uri? ImageUrl);

public static partial class LinkMetadataParser
{
    private const int MaxTitleLength = 200;
    private const int MaxDescriptionLength = 300;
    private const int MaxSiteNameLength = 100;

    [GeneratedRegex(@"<meta\b[^>]*>", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 1000)]
    private static partial Regex MetaTag();

    [GeneratedRegex(@"([a-zA-Z_:][-a-zA-Z0-9_:.]*)\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s""'=<>`]+))", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Attribute();

    [GeneratedRegex(@"<title\b[^>]*>(.*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline, matchTimeoutMilliseconds: 1000)]
    private static partial Regex TitleTag();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    public static LinkMetadata? Parse(string html, Uri pageUrl)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match tag in MetaTag().Matches(html))
        {
            var attributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (Match attribute in Attribute().Matches(tag.Value))
            {
                var value = attribute.Groups[2].Success ? attribute.Groups[2].Value
                    : attribute.Groups[3].Success ? attribute.Groups[3].Value
                    : attribute.Groups[4].Value;
                attributes.TryAdd(attribute.Groups[1].Value, value);
            }

            var key = attributes.GetValueOrDefault("property") ?? attributes.GetValueOrDefault("name");
            if (key is not null && attributes.TryGetValue("content", out var content))
            {
                values.TryAdd(key, content);
            }
        }

        string? First(params string[] keys) =>
            keys.Select(key => Clean(values.GetValueOrDefault(key))).FirstOrDefault(value => !string.IsNullOrEmpty(value));

        var titleTag = TitleTag().Match(html);
        var title = First("og:title", "twitter:title") ?? Clean(titleTag.Success ? titleTag.Groups[1].Value : null);
        if (string.IsNullOrEmpty(title))
        {
            return null;
        }

        var image = First("og:image:secure_url", "og:image", "og:image:url", "twitter:image", "twitter:image:src");
        Uri? imageUrl = null;
        if (image is not null && Uri.TryCreate(pageUrl, image, out var resolved) && resolved.Scheme is "http" or "https")
        {
            imageUrl = resolved;
        }

        return new LinkMetadata(
            Truncate(title, MaxTitleLength)!,
            Truncate(First("og:description", "twitter:description", "description"), MaxDescriptionLength),
            Truncate(First("og:site_name") ?? pageUrl.Host, MaxSiteNameLength),
            imageUrl);
    }

    private static string? Clean(string? value) =>
        value is null ? null : Whitespace().Replace(WebUtility.HtmlDecode(value), " ").Trim();

    private static string? Truncate(string? value, int maxLength) =>
        value is null || value.Length <= maxLength ? value : value[..(maxLength - 1)].TrimEnd() + "…";
}
