namespace NEText.Api.Dtos;

public record UserDto(Guid Id, string Username, DateTime CreatedAtUtc, string? AvatarUrl);

public record PresenceDto(Guid UserId, bool IsOnline, DateTime? LastSeenAtUtc);

public record CurrentUserDto(Guid Id, string Username, string Email, DateTime CreatedAtUtc, string? AvatarUrl);
