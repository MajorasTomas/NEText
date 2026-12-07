using NEText.Api.Dtos;
using NEText.Api.Entities;

namespace NEText.Api.Services;

public interface ISessionService
{
    Task<LoginResponse> StartAsync(User user);

    Task<LoginResponse> RefreshAsync(string refreshToken);

    Task LogoutAsync(string refreshToken);

    Task RevokeAllAsync(Guid userId);
}
