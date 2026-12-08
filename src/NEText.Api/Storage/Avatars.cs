namespace NEText.Api.Storage;

public static class Avatars
{
    public static string? UrlFor(Guid? avatarId) => avatarId is Guid id ? $"/api/avatars/{id}" : null;

    public static string StorageKey(Guid avatarId) => $"avatar_{avatarId:N}.jpg";
}
