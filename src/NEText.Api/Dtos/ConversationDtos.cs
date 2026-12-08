using System.ComponentModel.DataAnnotations;
using NEText.Api.Entities;
using NEText.Api.Services;

namespace NEText.Api.Dtos;

public record StartConversationRequest(
    [Required] Guid? UserId
);

public record ConversationDto(
    Guid Id,
    ConversationType Type,
    string? Name,
    string? AvatarUrl,
    UserDto? OtherUser,
    int MemberCount,
    MessageDto? LastMessage,
    int UnreadCount,
    DateTime CreatedAtUtc,
    IReadOnlyList<ReadReceiptDto> ReadReceipts
);

public record ReadReceiptDto(Guid UserId, string Username, DateTime? LastReadAtUtc);

public record ConversationReadDto(Guid ConversationId, Guid UserId, DateTime LastReadAtUtc);

public record TypingDto(Guid ConversationId, Guid UserId, string Username);

public class MessageListQuery
{
    public Guid? Before { get; set; }

    [Range(1, 100)]
    public int Limit { get; set; } = 50;

    public bool IncludeDeleted { get; set; } = true;

    public bool UnreadOnly { get; set; }
}

public class MessageSearchQuery
{
    [Required, MinLength(2), MaxLength(100)]
    public string Q { get; set; } = "";

    [Range(1, 100)]
    public int Limit { get; set; } = 50;
}

public record SendMessageRequest(
    [Required, MinLength(1), MaxLength(4000)] string Text,
    Guid? ReplyToMessageId = null
);

public record EditMessageRequest(
    [Required, MinLength(1), MaxLength(4000)] string Text
);

public record MessageDto(
    Guid Id,
    Guid ConversationId,
    Guid SenderId,
    string SenderUsername,
    string? SenderAvatarUrl,
    string? Text,
    DateTime SentAtUtc,
    DateTime? EditedAtUtc,
    bool IsDeleted
)
{
    public IReadOnlyList<AttachmentDto> Attachments { get; init; } = [];

    public IReadOnlyList<ReactionDto> Reactions { get; init; } = [];

    public ReplyPreviewDto? ReplyTo { get; init; }
}

public record ReplyPreviewDto(
    Guid Id,
    Guid SenderId,
    string SenderUsername,
    string? Text,
    bool IsDeleted,
    int AttachmentCount,
    bool IsVoice
);

public record ReactionDto(Guid UserId, string Username, string Emoji);

public record SetReactionRequest(
    [Required] string Emoji
);

public record AttachmentDto(
    Guid Id,
    string FileName,
    string ContentType,
    long SizeBytes,
    int Width,
    int Height,
    string Url,
    string ThumbnailUrl,
    int? DurationMs
);

public class SendImagesRequest
{
    [MaxLength(4000)]
    public string? Text { get; set; }

    [Required, MinLength(1, ErrorMessage = "Attach at least one image.")]
    public List<IFormFile> Images { get; set; } = new();

    public Guid? ReplyToMessageId { get; set; }
}

public class SendVoiceRequest
{
    [Required(ErrorMessage = "Attach a recording.")]
    public IFormFile? Audio { get; set; }

    [Range(1, AttachmentService.MaxVoiceDurationMs, ErrorMessage = "A voice message can be at most 5 minutes long.")]
    public int? DurationMs { get; set; }

    public Guid? ReplyToMessageId { get; set; }
}
