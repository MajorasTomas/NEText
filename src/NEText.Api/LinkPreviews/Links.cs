using System.Text.RegularExpressions;

namespace NEText.Api.LinkPreviews;

public static partial class Links
{
    private const int MaxUrlLength = 2048;

    [GeneratedRegex(@"https?://[^\s<>""']+", RegexOptions.IgnoreCase)]
    private static partial Regex UrlPattern();

    public static Uri? FindFirstUrl(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        foreach (Match match in UrlPattern().Matches(text))
        {
            var candidate = TrimTrailingPunctuation(match.Value);
            if (candidate.Length <= MaxUrlLength
                && Uri.TryCreate(candidate, UriKind.Absolute, out var uri)
                && uri.Scheme is "http" or "https"
                && uri.Host.Length > 0)
            {
                return uri;
            }
        }
        return null;
    }

    private static string TrimTrailingPunctuation(string url)
    {
        while (url.Length > 0)
        {
            var last = url[^1];
            if (".,;:!?".Contains(last) || (last == ')' && url.Count(c => c == ')') > url.Count(c => c == '(')))
            {
                url = url[..^1];
                continue;
            }
            break;
        }
        return url;
    }
}
