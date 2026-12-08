using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NEText.Api.Auth;
using NEText.Api.Data;
using NEText.Api.Dtos;
using NEText.Api.Entities;
using NEText.Api.Errors;
using NEText.Api.Storage;

namespace NEText.Api.Services;

public class SessionService : ISessionService
{
    private static readonly TimeSpan ReuseGracePeriod = TimeSpan.FromSeconds(30);

    private readonly AppDbContext _db;
    private readonly ITokenService _tokens;
    private readonly JwtOptions _options;

    public SessionService(AppDbContext db, ITokenService tokens, IOptions<JwtOptions> options)
    {
        _db = db;
        _tokens = tokens;
        _options = options.Value;
    }

    public async Task<LoginResponse> StartAsync(User user)
    {
        await RemoveStaleTokensAsync(user.Id);
        var response = Issue(user);
        await _db.SaveChangesAsync();
        return response;
    }

    public async Task<LoginResponse> RefreshAsync(string refreshToken)
    {
        var now = DateTime.UtcNow;
        var stored = await FindAsync(refreshToken);

        if (stored is null
            || stored.ExpiresAtUtc <= now
            || stored.User.DeletedAtUtc is not null
            || stored.RevokedAtUtc < now - ReuseGracePeriod)
        {
            throw new UnauthorizedException("Your session has expired. Please log in again.");
        }

        await RemoveStaleTokensAsync(stored.UserId);
        stored.RevokedAtUtc ??= now;
        var response = Issue(stored.User);
        await _db.SaveChangesAsync();
        return response;
    }

    public async Task LogoutAsync(string refreshToken)
    {
        var stored = await FindAsync(refreshToken);
        if (stored is not null)
        {
            _db.RefreshTokens.Remove(stored);
            await _db.SaveChangesAsync();
        }
    }

    public async Task RevokeAllAsync(Guid userId)
    {
        await _db.RefreshTokens.Where(t => t.UserId == userId).ExecuteDeleteAsync();
    }

    private Task RemoveStaleTokensAsync(Guid userId)
    {
        var now = DateTime.UtcNow;
        var revokedBefore = now - ReuseGracePeriod;
        return _db.RefreshTokens
            .Where(t => t.UserId == userId && (t.ExpiresAtUtc <= now || t.RevokedAtUtc < revokedBefore))
            .ExecuteDeleteAsync();
    }

    private LoginResponse Issue(User user)
    {
        var now = DateTime.UtcNow;
        var access = _tokens.CreateToken(user);
        var refreshToken = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        var refreshExpiresAtUtc = now.AddDays(_options.RefreshTokenDays);

        _db.RefreshTokens.Add(new RefreshToken
        {
            Id = Guid.CreateVersion7(),
            UserId = user.Id,
            TokenHash = Hash(refreshToken),
            CreatedAtUtc = now,
            ExpiresAtUtc = refreshExpiresAtUtc
        });

        return new LoginResponse(
            access.Token,
            access.ExpiresAtUtc,
            refreshToken,
            refreshExpiresAtUtc,
            new CurrentUserDto(user.Id, user.Username, user.Email, user.CreatedAtUtc, Avatars.UrlFor(user.AvatarId)));
    }

    private Task<RefreshToken?> FindAsync(string refreshToken)
    {
        var hash = Hash(refreshToken);
        return _db.RefreshTokens.Include(t => t.User).FirstOrDefaultAsync(t => t.TokenHash == hash);
    }

    private static string Hash(string token) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
