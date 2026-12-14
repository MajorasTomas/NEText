using System.Collections.Concurrent;
using NEText.Api.LinkPreviews;

namespace NEText.Api.Tests.Infrastructure;

public class FakeLinkPreviewFetcher : ILinkPreviewFetcher
{
    public const string Host = "preview.test";

    public ConcurrentDictionary<string, LinkMetadata> Pages { get; } = new();

    public Task<LinkMetadata?> FetchPageAsync(Uri url, CancellationToken cancellationToken)
    {
        if (Pages.TryGetValue(url.AbsoluteUri, out var page))
        {
            return Task.FromResult<LinkMetadata?>(page);
        }
        if (url.Host == Host && !url.AbsolutePath.StartsWith("/empty"))
        {
            return Task.FromResult<LinkMetadata?>(new LinkMetadata(
                $"Title of {url.AbsolutePath.Trim('/')}",
                "A page used in tests",
                "Preview Test",
                new Uri($"https://{Host}/image.png")));
        }
        return Task.FromResult<LinkMetadata?>(null);
    }

    public Task<byte[]?> FetchImageAsync(Uri url, CancellationToken cancellationToken) =>
        Task.FromResult<byte[]?>(url.Host == Host ? TestImages.Create(1200, 630) : null);
}
