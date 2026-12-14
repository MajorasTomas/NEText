using NEText.Api.Dtos;
using NEText.Api.Entities;

namespace NEText.Api.Services;

public interface IAttachmentService
{
    Task<List<Attachment>> StoreImagesAsync(Guid messageId, IReadOnlyList<IFormFile> images);

    Task<List<Attachment>> StoreFilesAsync(Guid messageId, IReadOnlyList<IFormFile> files);

    Task<List<Attachment>> CopyAsync(Guid messageId, IReadOnlyList<Attachment> originals);

    Task<Attachment> StoreVoiceAsync(Guid messageId, IFormFile audio, int? durationMs);

    Task<List<MessageDto>> IncludeAttachmentsAsync(List<MessageDto> messages);

    Task<List<string>> GetFileKeysForMessageAsync(Guid messageId);

    Task<List<string>> GetFileKeysForConversationAsync(Guid conversationId);

    void DeleteFiles(IEnumerable<string> keys);

    Task<AttachmentFile?> OpenAsync(Guid attachmentId, string variant);
}

public record AttachmentFile(Stream Content, string ContentType, string FileName);
