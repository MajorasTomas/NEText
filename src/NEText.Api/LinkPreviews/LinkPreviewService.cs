using Microsoft.EntityFrameworkCore;
using NEText.Api.Data;
using NEText.Api.Entities;
using NEText.Api.Errors;
using NEText.Api.Services;
using NEText.Api.Storage;

namespace NEText.Api.LinkPreviews;

public class LinkPreviewService
{
    private readonly AppDbContext _db;
    private readonly ILinkPreviewFetcher _fetcher;
    private readonly IFileStorage _storage;
    private readonly IAttachmentService _attachments;
    private readonly IConversationService _conversations;
    private readonly IChatNotifier _notifier;

    public LinkPreviewService(AppDbContext db, ILinkPreviewFetcher fetcher, IFileStorage storage,
        IAttachmentService attachments, IConversationService conversations, IChatNotifier notifier)
    {
        _db = db;
        _fetcher = fetcher;
        _storage = storage;
        _attachments = attachments;
        _conversations = conversations;
        _notifier = notifier;
    }

    public static string? ImageUrlFor(Guid previewId, string? imageKey) =>
        imageKey is null ? null : $"/api/link-previews/{previewId}/image";

    public async Task GenerateAsync(Guid messageId, CancellationToken cancellationToken)
    {
        var url = await CurrentUrlAsync(messageId, cancellationToken);
        if (url is null || await _db.LinkPreviews.AnyAsync(p => p.MessageId == messageId && p.Url == url.AbsoluteUri, cancellationToken))
        {
            return;
        }

        var page = await _fetcher.FetchPageAsync(url, cancellationToken);
        if (page is null)
        {
            return;
        }

        var preview = new LinkPreview
        {
            Id = Guid.CreateVersion7(),
            MessageId = messageId,
            Url = url.AbsoluteUri,
            Title = page.Title,
            Description = page.Description,
            SiteName = page.SiteName,
            CreatedAtUtc = DateTime.UtcNow
        };
        await StoreImageAsync(preview, page.ImageUrl, cancellationToken);

        if ((await CurrentUrlAsync(messageId, cancellationToken))?.AbsoluteUri != preview.Url)
        {
            DeleteImage(preview);
            return;
        }

        var stale = await _db.LinkPreviews.Where(p => p.MessageId == messageId).ToListAsync(cancellationToken);
        _db.LinkPreviews.RemoveRange(stale);
        _db.LinkPreviews.Add(preview);
        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            DeleteImage(preview);
            throw;
        }
        _attachments.DeleteFiles(stale.Where(p => p.ImageKey is not null).Select(p => p.ImageKey!));

        await _notifier.MessageUpdatedAsync(await _conversations.LoadMessageAsync(messageId));
    }

    public async Task<(Stream Content, string ContentType)?> OpenImageAsync(Guid previewId)
    {
        var preview = await _db.LinkPreviews
            .Where(p => p.Id == previewId && p.ImageKey != null && p.Message.DeletedAtUtc == null)
            .Select(p => new { p.ImageKey, p.ImageContentType })
            .FirstOrDefaultAsync();
        if (preview is null || _storage.OpenRead(preview.ImageKey!) is not { } content)
        {
            return null;
        }
        return (content, preview.ImageContentType ?? "image/jpeg");
    }

    private async Task<Uri?> CurrentUrlAsync(Guid messageId, CancellationToken cancellationToken)
    {
        var text = await _db.Messages
            .Where(m => m.Id == messageId && m.DeletedAtUtc == null)
            .Select(m => m.Text)
            .FirstOrDefaultAsync(cancellationToken);
        return Links.FindFirstUrl(text);
    }

    private async Task StoreImageAsync(LinkPreview preview, Uri? imageUrl, CancellationToken cancellationToken)
    {
        if (imageUrl is null || await _fetcher.FetchImageAsync(imageUrl, cancellationToken) is not { } bytes)
        {
            return;
        }

        ProcessedImage image;
        try
        {
            image = ImageProcessor.Process(bytes);
        }
        catch (BadRequestException)
        {
            return;
        }

        var key = $"preview_{preview.Id:N}{image.Extension}";
        await _storage.SaveAsync(key, image.Thumbnail);
        preview.ImageKey = key;
        preview.ImageContentType = image.ContentType;
    }

    private void DeleteImage(LinkPreview preview)
    {
        if (preview.ImageKey is not null)
        {
            _attachments.DeleteFiles([preview.ImageKey]);
        }
    }
}
