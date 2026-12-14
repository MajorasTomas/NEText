namespace NEText.Web.Models;

public enum FriendRequestStatus
{
    Pending,
    Accepted,
    Declined
}

public enum ConversationType
{
    Direct,
    Group
}

public enum ParticipantRole
{
    Member,
    Admin
}

public record UserDto(Guid Id, string Username, DateTime CreatedAtUtc, string? AvatarUrl);

public record CurrentUserDto(Guid Id, string Username, string Email, DateTime CreatedAtUtc, string? AvatarUrl);

public record LoginResponse(
    string AccessToken,
    DateTime ExpiresAtUtc,
    string RefreshToken,
    DateTime RefreshTokenExpiresAtUtc,
    CurrentUserDto User);

public record BlockedUserDto(UserDto User, DateTime BlockedAtUtc);

public record FriendRequestDto(
    Guid Id,
    UserDto From,
    UserDto To,
    FriendRequestStatus Status,
    DateTime CreatedAtUtc,
    DateTime? RespondedAtUtc);

public record FriendDto(Guid UserId, string Username, DateTime FriendsSinceUtc);

public record MessageDto(
    Guid Id,
    Guid ConversationId,
    Guid SenderId,
    string SenderUsername,
    string? SenderAvatarUrl,
    string? Text,
    DateTime SentAtUtc,
    DateTime? EditedAtUtc,
    bool IsDeleted)
{
    public IReadOnlyList<AttachmentDto> Attachments { get; init; } = [];

    public IReadOnlyList<ReactionDto> Reactions { get; init; } = [];

    public MessagePreviewDto? ReplyTo { get; init; }

    public bool IsForwarded { get; init; }

    public DateTime? PinnedAtUtc { get; init; }

    public IReadOnlyList<UserRefDto> Mentions { get; init; } = [];

    public PollDto? Poll { get; init; }

    public LinkPreviewDto? LinkPreview { get; init; }

    public bool IsMentioned(Guid? userId) => userId is Guid id && Mentions.Any(mention => mention.UserId == id);
}

public record MessagePreviewDto(
    Guid Id,
    Guid SenderId,
    string SenderUsername,
    string? Text,
    bool IsDeleted,
    int AttachmentCount,
    bool IsVoice,
    bool HasFiles);

public record UserRefDto(Guid UserId, string Username);

public record PollDto(bool AllowMultiple, IReadOnlyList<PollOptionDto> Options);

public record PollOptionDto(Guid Id, string Text, IReadOnlyList<UserRefDto> Voters);

public record LinkPreviewDto(string Url, string Title, string? Description, string? SiteName, string? ImageUrl);

public record GroupInviteDto(string Code);

public record InvitePreviewDto(Guid GroupId, string Name, string? AvatarUrl, int MemberCount, bool IsMember);

public record ReactionDto(Guid UserId, string Username, string Emoji);

public record ImageUpload(string FileName, string ContentType, byte[] Content);

public record FileUpload(string FileName, byte[] Content);

public record AttachmentDto(
    Guid Id,
    string FileName,
    string ContentType,
    long SizeBytes,
    int Width,
    int Height,
    string Url,
    string ThumbnailUrl,
    int? DurationMs)
{
    public bool IsAudio => ContentType.StartsWith("audio/", StringComparison.OrdinalIgnoreCase);

    public bool IsImage => ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase);

    public bool IsFile => !IsAudio && !IsImage;

    public string Size => SizeBytes switch
    {
        < 1024 => $"{SizeBytes} B",
        < 1024 * 1024 => $"{SizeBytes / 1024.0:0.#} KB",
        _ => $"{SizeBytes / 1024.0 / 1024.0:0.#} MB"
    };
}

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
    int PinnedCount)
{
    public bool IsMuted => MutedUntilUtc > DateTime.UtcNow;

    public bool IsMutedForever => MutedUntilUtc?.Year >= 9999;

    public string Title => Type == ConversationType.Group
        ? Name ?? "Group"
        : OtherUser?.Username ?? "Unknown user";

    public string? ImageUrl => Type == ConversationType.Group ? AvatarUrl : OtherUser?.AvatarUrl;
}

public record ReadReceiptDto(Guid UserId, string Username, DateTime? LastReadAtUtc);

public record ConversationReadDto(Guid ConversationId, Guid UserId, DateTime LastReadAtUtc);

public record TypingDto(Guid ConversationId, Guid UserId, string Username);

public record PresenceDto(Guid UserId, bool IsOnline, DateTime? LastSeenAtUtc);

public record GroupMemberDto(UserDto User, ParticipantRole Role, string? Nickname, DateTime JoinedAtUtc);
