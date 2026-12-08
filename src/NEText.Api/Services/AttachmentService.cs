using Microsoft.EntityFrameworkCore;
using NEText.Api.Data;
using NEText.Api.Dtos;
using NEText.Api.Entities;
using NEText.Api.Errors;
using NEText.Api.Storage;

namespace NEText.Api.Services;

public class AttachmentService : IAttachmentService
{
    public const int MaxImagesPerMessage = 5;
    public const long MaxImageBytes = 10 * 1024 * 1024;
    public const long MaxVoiceBytes = 5 * 1024 * 1024;
    public const int MaxVoiceDurationMs = 5 * 60 * 1000;

    private readonly AppDbContext _db;
    private readonly IFileStorage _storage;
    private readonly AttachmentUrlSigner _signer;
    private readonly ILogger<AttachmentService> _logger;

    public AttachmentService(AppDbContext db, IFileStorage storage, AttachmentUrlSigner signer, ILogger<AttachmentService> logger)
    {
        _db = db;
        _storage = storage;
        _signer = signer;
        _logger = logger;
    }

    public async Task<List<Attachment>> StoreImagesAsync(Guid messageId, IReadOnlyList<IFormFile> images)
    {
        if (images.Count == 0)
        {
            return [];
        }
        if (images.Count > MaxImagesPerMessage)
        {
            throw new BadRequestException($"You can send at most {MaxImagesPerMessage} images at once.");
        }
        if (images.FirstOrDefault(image => image.Length > MaxImageBytes) is { } tooBig)
        {
            throw new BadRequestException($"'{tooBig.FileName}' is larger than {MaxImageBytes / 1024 / 1024} MB.");
        }
        if (images.Any(image => image.Length == 0))
        {
            throw new BadRequestException("Empty files can't be sent.");
        }

        var processed = new List<(IFormFile Upload, ProcessedImage Image)>();
        foreach (var upload in images)
        {
            using var buffer = new MemoryStream();
            await upload.CopyToAsync(buffer);
            processed.Add((upload, ImageProcessor.Process(buffer.ToArray())));
        }

        var now = DateTime.UtcNow;
        var attachments = new List<Attachment>();
        try
        {
            foreach (var (upload, image) in processed)
            {
                var id = Guid.CreateVersion7();
                var attachment = new Attachment
                {
                    Id = id,
                    MessageId = messageId,
                    FileName = CleanFileName(upload.FileName, image.Extension),
                    ContentType = image.ContentType,
                    SizeBytes = image.Full.LongLength,
                    Width = image.Width,
                    Height = image.Height,
                    StorageKey = $"{id:N}{image.Extension}",
                    ThumbnailKey = ReferenceEquals(image.Full, image.Thumbnail)
                        ? $"{id:N}{image.Extension}"
                        : $"{id:N}_thumb{image.Extension}",
                    CreatedAtUtc = now
                };
                attachments.Add(attachment);

                await _storage.SaveAsync(attachment.StorageKey, image.Full);
                if (attachment.ThumbnailKey != attachment.StorageKey)
                {
                    await _storage.SaveAsync(attachment.ThumbnailKey, image.Thumbnail);
                }
            }
        }
        catch
        {
            DeleteFiles(KeysOf(attachments));
            throw;
        }

        return attachments;
    }

    public async Task<Attachment> StoreVoiceAsync(Guid messageId, IFormFile audio, int? durationMs)
    {
        if (audio.Length == 0)
        {
            throw new BadRequestException("The recording is empty.");
        }
        if (audio.Length > MaxVoiceBytes)
        {
            throw new BadRequestException($"A voice message can be at most {MaxVoiceBytes / 1024 / 1024} MB.");
        }

        using var buffer = new MemoryStream();
        await audio.CopyToAsync(buffer);
        var bytes = buffer.ToArray();
        var (contentType, extension) = AudioFormat.Detect(bytes)
            ?? throw new BadRequestException("Only WebM, Ogg, MP4/M4A, MP3 and WAV recordings are supported.");

        var id = Guid.CreateVersion7();
        var key = $"{id:N}{extension}";
        await _storage.SaveAsync(key, bytes);

        return new Attachment
        {
            Id = id,
            MessageId = messageId,
            FileName = $"voice-message{extension}",
            ContentType = contentType,
            SizeBytes = bytes.LongLength,
            StorageKey = key,
            ThumbnailKey = key,
            DurationMs = durationMs,
            CreatedAtUtc = DateTime.UtcNow
        };
    }

    public async Task<List<MessageDto>> IncludeAttachmentsAsync(List<MessageDto> messages)
    {
        var ids = messages.Where(m => !m.IsDeleted).Select(m => m.Id).ToList();
        if (ids.Count == 0)
        {
            return messages;
        }

        var rows = await _db.Attachments
            .Where(a => ids.Contains(a.MessageId))
            .OrderBy(a => a.Id)
            .ToListAsync();
        if (rows.Count == 0)
        {
            return messages;
        }

        var byMessage = rows.ToLookup(a => a.MessageId);
        return messages
            .Select(m => byMessage.Contains(m.Id) ? m with { Attachments = byMessage[m.Id].Select(ToDto).ToList() } : m)
            .ToList();
    }

    public async Task<List<string>> GetFileKeysForMessageAsync(Guid messageId)
    {
        return KeysOf(await _db.Attachments.Where(a => a.MessageId == messageId).ToListAsync());
    }

    public async Task<List<string>> GetFileKeysForConversationAsync(Guid conversationId)
    {
        return KeysOf(await _db.Attachments.Where(a => a.Message.ConversationId == conversationId).ToListAsync());
    }

    public void DeleteFiles(IEnumerable<string> keys)
    {
        foreach (var key in keys.Distinct())
        {
            try
            {
                _storage.Delete(key);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not delete stored file {Key}", key);
            }
        }
    }

    public async Task<AttachmentFile?> OpenAsync(Guid attachmentId, string variant)
    {
        var attachment = await _db.Attachments.FirstOrDefaultAsync(a => a.Id == attachmentId && a.Message.DeletedAtUtc == null);
        if (attachment is null)
        {
            return null;
        }

        var key = variant == AttachmentUrlSigner.Thumbnail ? attachment.ThumbnailKey : attachment.StorageKey;
        var content = _storage.OpenRead(key);
        return content is null ? null : new AttachmentFile(content, attachment.ContentType, attachment.FileName);
    }

    private AttachmentDto ToDto(Attachment a) => new(
        a.Id,
        a.FileName,
        a.ContentType,
        a.SizeBytes,
        a.Width,
        a.Height,
        _signer.CreateUrl(a.Id, AttachmentUrlSigner.Full),
        _signer.CreateUrl(a.Id, AttachmentUrlSigner.Thumbnail),
        a.DurationMs);

    private static List<string> KeysOf(IEnumerable<Attachment> attachments) =>
        attachments.SelectMany(a => new[] { a.StorageKey, a.ThumbnailKey }).Distinct().ToList();

    private static string CleanFileName(string fileName, string extension)
    {
        var name = Path.GetFileNameWithoutExtension(Path.GetFileName(fileName ?? ""));
        var safe = new string(name.Where(c => !char.IsControl(c) && !Path.GetInvalidFileNameChars().Contains(c)).ToArray()).Trim();
        if (safe.Length == 0)
        {
            safe = "image";
        }
        return (safe.Length > 100 ? safe[..100] : safe) + extension;
    }
}
