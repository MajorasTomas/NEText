namespace NEText.Api.Entities;

public class User
{
    public Guid Id { get; set; }

    public string Username { get; set; } = string.Empty;

    public string Email { get; set; } = string.Empty;

    public string PasswordHash { get; set; } = string.Empty;

    public Guid SecurityStamp { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    public Guid? AvatarId { get; set; }

    public DateTime? LastSeenAtUtc { get; set; }

    public DateTime? DeletedAtUtc { get; set; }
}
