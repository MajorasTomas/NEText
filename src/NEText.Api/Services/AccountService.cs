using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using NEText.Api.Data;
using NEText.Api.Dtos;
using NEText.Api.Entities;
using NEText.Api.Errors;
using NEText.Api.Storage;
using Npgsql;

namespace NEText.Api.Services;

public class AccountService : IAccountService
{
    private readonly AppDbContext _db;
    private readonly IPasswordHasher<User> _passwordHasher;
    private readonly ISessionService _sessions;
    private readonly IFriendService _friends;
    private readonly IGroupService _groups;
    private readonly IChatNotifier _notifier;
    private readonly IAvatarService _avatars;

    public AccountService(
        AppDbContext db,
        IPasswordHasher<User> passwordHasher,
        ISessionService sessions,
        IFriendService friends,
        IGroupService groups,
        IChatNotifier notifier,
        IAvatarService avatars)
    {
        _db = db;
        _passwordHasher = passwordHasher;
        _sessions = sessions;
        _friends = friends;
        _groups = groups;
        _notifier = notifier;
        _avatars = avatars;
    }

    public async Task<CurrentUserDto> ChangeUsernameAsync(Guid myId, string username)
    {
        var user = await FindMeAsync(myId);
        var newUsername = username.Trim().ToLowerInvariant();

        if (user.Username == newUsername)
        {
            return ToDto(user);
        }
        if (await _db.Users.AnyAsync(u => u.Username == newUsername))
        {
            throw new ConflictException("Username is already taken.");
        }

        user.Username = newUsername;
        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new ConflictException("Username is already taken.");
        }

        await NotifyProfileChangedAsync(myId);
        return ToDto(user);
    }

    public async Task<CurrentUserDto> SetAvatarAsync(Guid myId, IFormFile image)
    {
        var user = await FindMeAsync(myId);
        var newAvatarId = await _avatars.SaveAsync(image);

        var oldAvatarId = user.AvatarId;
        user.AvatarId = newAvatarId;
        try
        {
            await _db.SaveChangesAsync();
        }
        catch
        {
            _avatars.Delete(newAvatarId);
            throw;
        }

        _avatars.Delete(oldAvatarId);
        await NotifyProfileChangedAsync(myId);
        return ToDto(user);
    }

    public async Task<CurrentUserDto> RemoveAvatarAsync(Guid myId)
    {
        var user = await FindMeAsync(myId);
        var oldAvatarId = user.AvatarId;
        if (oldAvatarId is null)
        {
            return ToDto(user);
        }

        user.AvatarId = null;
        await _db.SaveChangesAsync();

        _avatars.Delete(oldAvatarId);
        await NotifyProfileChangedAsync(myId);
        return ToDto(user);
    }

    public async Task<LoginResponse> ChangePasswordAsync(Guid myId, string currentPassword, string newPassword)
    {
        var user = await FindMeAsync(myId);
        RequirePassword(user, currentPassword, "Current password is incorrect.");

        if (currentPassword == newPassword)
        {
            throw new BadRequestException("The new password must be different from the current one.");
        }

        user.PasswordHash = _passwordHasher.HashPassword(user, newPassword);
        user.SecurityStamp = Guid.NewGuid();
        await _sessions.RevokeAllAsync(myId);

        return await _sessions.StartAsync(user);
    }

    public async Task DeleteAsync(Guid myId, string password)
    {
        var user = await FindMeAsync(myId);
        RequirePassword(user, password, "Password is incorrect.");

        var friendIds = await _friends.GetFriendIdsAsync(myId);
        var chatPartnerIds = await GetChatPartnerIdsAsync(myId);

        var groupIds = await _db.ConversationParticipants
            .Where(p => p.UserId == myId && p.Conversation.Type == ConversationType.Group)
            .Select(p => p.ConversationId)
            .ToListAsync();
        foreach (var groupId in groupIds)
        {
            await _groups.LeaveAsync(myId, groupId);
        }

        await _db.FriendRequests.Where(r => r.FromUserId == myId || r.ToUserId == myId).ExecuteDeleteAsync();
        await _db.UserBlocks.Where(b => b.BlockerId == myId || b.BlockedId == myId).ExecuteDeleteAsync();
        await _db.MessageReactions.Where(r => r.UserId == myId).ExecuteDeleteAsync();
        await _sessions.RevokeAllAsync(myId);

        user.Username = $"deleted-user-{user.Id.ToString("N")[^12..]}";
        user.Email = $"{user.Id:N}@deleted.invalid";
        user.PasswordHash = string.Empty;
        user.SecurityStamp = Guid.NewGuid();
        user.DeletedAtUtc = DateTime.UtcNow;
        var oldAvatarId = user.AvatarId;
        user.AvatarId = null;
        await _db.SaveChangesAsync();

        _avatars.Delete(oldAvatarId);

        await _notifier.FriendsChangedAsync(friendIds);
        await _notifier.ConversationsChangedAsync(chatPartnerIds);
    }

    private async Task NotifyProfileChangedAsync(Guid myId)
    {
        await _notifier.FriendsChangedAsync(await _friends.GetFriendIdsAsync(myId));
        await _notifier.ConversationsChangedAsync([myId, .. await GetChatPartnerIdsAsync(myId)]);
    }

    private async Task<User> FindMeAsync(Guid myId)
    {
        return await _db.Users.FirstOrDefaultAsync(u => u.Id == myId && u.DeletedAtUtc == null)
               ?? throw new UnauthorizedException("User from token no longer exists.");
    }

    private void RequirePassword(User user, string password, string error)
    {
        if (_passwordHasher.VerifyHashedPassword(user, user.PasswordHash, password) == PasswordVerificationResult.Failed)
        {
            throw new BadRequestException(error);
        }
    }

    private Task<List<Guid>> GetChatPartnerIdsAsync(Guid myId)
    {
        return _db.ConversationParticipants
            .Where(p => p.UserId != myId
                        && _db.ConversationParticipants.Any(mine => mine.UserId == myId && mine.ConversationId == p.ConversationId))
            .Select(p => p.UserId)
            .Distinct()
            .ToListAsync();
    }

    private static CurrentUserDto ToDto(User user) =>
        new(user.Id, user.Username, user.Email, user.CreatedAtUtc, Avatars.UrlFor(user.AvatarId));
}
