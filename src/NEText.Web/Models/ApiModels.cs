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
}

public record ReactionDto(Guid UserId, string Username, string Emoji);

public record ImageUpload(string FileName, string ContentType, byte[] Content);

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
}

public record ConversationDto(
    Guid Id,
    ConversationType Type,
    string? Name,
    UserDto? OtherUser,
    int MemberCount,
    MessageDto? LastMessage,
    int UnreadCount,
    DateTime CreatedAtUtc)
{
    public string Title => Type == ConversationType.Group
        ? Name ?? "Group"
        : OtherUser?.Username ?? "Unknown user";
}

public record GroupMemberDto(UserDto User, ParticipantRole Role, string? Nickname, DateTime JoinedAtUtc);
