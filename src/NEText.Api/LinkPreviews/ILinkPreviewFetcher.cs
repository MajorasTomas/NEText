namespace NEText.Api.LinkPreviews;

public interface ILinkPreviewFetcher
{
    Task<LinkMetadata?> FetchPageAsync(Uri url, CancellationToken cancellationToken);

    Task<byte[]?> FetchImageAsync(Uri url, CancellationToken cancellationToken);
}
