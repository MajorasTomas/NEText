namespace NEText.Api.Services;

public interface IAvatarService
{
    Task<Guid> SaveAsync(IFormFile image);

    void Delete(Guid? avatarId);

    Task<Stream?> OpenAsync(Guid avatarId);
}
