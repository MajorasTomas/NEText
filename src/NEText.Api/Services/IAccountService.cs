using NEText.Api.Dtos;

namespace NEText.Api.Services;

public interface IAccountService
{
    Task<CurrentUserDto> ChangeUsernameAsync(Guid myId, string username);

    Task<LoginResponse> ChangePasswordAsync(Guid myId, string currentPassword, string newPassword);

    Task DeleteAsync(Guid myId, string password);

    Task<CurrentUserDto> SetAvatarAsync(Guid myId, IFormFile image);

    Task<CurrentUserDto> RemoveAvatarAsync(Guid myId);

    Task<Stream?> OpenAvatarAsync(Guid avatarId);
}
