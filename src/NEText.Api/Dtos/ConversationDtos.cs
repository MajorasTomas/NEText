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
    IReadOnlyList<ReadReceiptDto> ReadReceipts,
    DateTime? MutedUntilUtc,
    MessagePreviewDto? PinnedMessage,
    int PinnedCount
);

public record MuteRequest(
    [Range(1, 525600, ErrorMessage = "Mute for between 1 minute and 1 year, or leave minutes empty to mute until you turn it back on.")]
    int? Minutes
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

    public MessagePreviewDto? ReplyTo { get; init; }

    public bool IsForwarded { get; init; }

    public DateTime? PinnedAtUtc { get; init; }

    public IReadOnlyList<UserRefDto> Mentions { get; init; } = [];

    public PollDto? Poll { get; init; }

    public LinkPreviewDto? LinkPreview { get; init; }
}

public record MessagePreviewDto(
    Guid Id,
    Guid SenderId,
    string SenderUsername,
    string? Text,
    bool IsDeleted,
    int AttachmentCount,
    bool IsVoice,
    bool HasFiles
);

public record UserRefDto(Guid UserId, string Username);

public record PollDto(bool AllowMultiple, IReadOnlyList<PollOptionDto> Options);

public record PollOptionDto(Guid Id, string Text, IReadOnlyList<UserRefDto> Voters);

public record LinkPreviewDto(string Url, string Title, string? Description, string? SiteName, string? ImageUrl);

public record ForwardMessageRequest(
    [Required] Guid? ConversationId
);

public record CreatePollRequest(
    [Required, MinLength(1), MaxLength(300)] string Question,
    [Required, MinLength(2, ErrorMessage = "A poll needs at least 2 options."), MaxLength(10, ErrorMessage = "A poll can have at most 10 options.")]
    List<string> Options,
    bool AllowMultiple = false
);

public record VoteRequest(
    [Required] List<Guid> OptionIds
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

public class SendFilesRequest
{
    [MaxLength(4000)]
    public string? Text { get; set; }

    [Required, MinLength(1, ErrorMessage = "Attach at least one file.")]
    public List<IFormFile> Files { get; set; } = new();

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
