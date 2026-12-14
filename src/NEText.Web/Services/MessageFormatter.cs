using System.Text.RegularExpressions;
using NEText.Web.Models;

namespace NEText.Web.Services;

public enum SegmentKind
{
    Text,
    Link,
    Mention
}

public record TextSegment(SegmentKind Kind, string Text, string? Href = null, bool IsMe = false);

public static partial class MessageFormatter
{
    [GeneratedRegex(@"(https?://[^\s<>""']+)|((?<![\w.@])@[A-Za-z0-9_.]{1,32})", RegexOptions.IgnoreCase)]
    private static partial Regex TokenPattern();

    [GeneratedRegex(@"(?:^|\s)@([A-Za-z0-9_.]*)$")]
    private static partial Regex TrailingMention();

    public static IReadOnlyList<TextSegment> Split(string text, IReadOnlyList<UserRefDto> mentions, Guid? myId)
    {
        var segments = new List<TextSegment>();
        var position = 0;
        foreach (Match match in TokenPattern().Matches(text))
        {
            var token = match.Value;
            TextSegment? segment = null;
            if (match.Groups[1].Success)
            {
                token = TrimTrailingPunctuation(token);
                if (Uri.TryCreate(token, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
                {
                    segment = new TextSegment(SegmentKind.Link, token, uri.AbsoluteUri);
                }
            }
            else
            {
                var name = token[1..];
                var mention = mentions.FirstOrDefault(m => string.Equals(m.Username, name, StringComparison.OrdinalIgnoreCase))
                              ?? mentions.FirstOrDefault(m => string.Equals(m.Username, name.TrimEnd('.'), StringComparison.OrdinalIgnoreCase));
                if (mention is not null)
                {
                    token = "@" + name[..mention.Username.Length];
                    segment = new TextSegment(SegmentKind.Mention, token, IsMe: mention.UserId == myId);
                }
            }

            if (segment is null)
            {
                continue;
            }
            if (match.Index > position)
            {
                segments.Add(new TextSegment(SegmentKind.Text, text[position..match.Index]));
            }
            segments.Add(segment);
            position = match.Index + token.Length;
        }

        if (position < text.Length)
        {
            segments.Add(new TextSegment(SegmentKind.Text, text[position..]));
        }
        return segments;
    }

    public static string? MentionQuery(string draft)
    {
        var match = TrailingMention().Match(draft);
        return match.Success ? match.Groups[1].Value : null;
    }

    public static string CompleteMention(string draft, string username)
    {
        var at = draft.LastIndexOf('@');
        return at < 0 ? draft : draft[..at] + "@" + username + " ";
    }

    public static string Summary(string? text, bool isDeleted, int attachmentCount, bool isVoice, bool hasFiles) =>
        isDeleted ? "message deleted"
        : !string.IsNullOrEmpty(text) ? text
        : isVoice ? "🎤 Voice message"
        : hasFiles ? (attachmentCount == 1 ? "📎 File" : $"📎 {attachmentCount} files")
        : attachmentCount == 1 ? "📷 Photo"
        : attachmentCount > 1 ? $"📷 {attachmentCount} photos"
        : "";

    public static string Summary(MessagePreviewDto preview) =>
        Summary(preview.Text, preview.IsDeleted, preview.AttachmentCount, preview.IsVoice, preview.HasFiles);

    public static string Summary(MessageDto message) =>
        message.Poll is not null ? $"📊 {message.Text}"
        : !string.IsNullOrEmpty(message.Text) || message.IsDeleted
            ? Summary(message.Text, message.IsDeleted, message.Attachments.Count, false, false)
        : message.Attachments.Any(a => a.IsAudio) ? "🎤 Voice message"
        : message.Attachments.Count(a => a.IsFile) is var files and > 0
            ? (files == 1 ? $"📎 {message.Attachments.First(a => a.IsFile).FileName}" : $"📎 {files} files")
        : Summary(null, false, message.Attachments.Count, false, false);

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
