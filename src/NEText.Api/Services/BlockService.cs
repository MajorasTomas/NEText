using Microsoft.EntityFrameworkCore;
using NEText.Api.Data;
using NEText.Api.Dtos;
using NEText.Api.Entities;
using NEText.Api.Errors;
using NEText.Api.Storage;
using Npgsql;

namespace NEText.Api.Services;

public class BlockService : IBlockService
{
    private readonly AppDbContext _db;
    private readonly IChatNotifier _notifier;

    public BlockService(AppDbContext db, IChatNotifier notifier)
    {
        _db = db;
        _notifier = notifier;
    }

    public async Task<List<BlockedUserDto>> GetBlockedAsync(Guid myId)
    {
        return await _db.UserBlocks
            .Where(b => b.BlockerId == myId)
            .OrderByDescending(b => b.CreatedAtUtc)
            .Select(b => new BlockedUserDto(
                new UserDto(b.Blocked.Id, b.Blocked.Username, b.Blocked.CreatedAtUtc, Avatars.UrlFor(b.Blocked.AvatarId)),
                b.CreatedAtUtc))
            .ToListAsync();
    }

    public async Task BlockAsync(Guid myId, Guid userId)
    {
        if (userId == myId)
        {
            throw new BadRequestException("You can't block yourself.");
        }
        if (!await _db.Users.AnyAsync(u => u.Id == userId && u.DeletedAtUtc == null))
        {
            throw new NotFoundException($"User '{userId}' was not found.");
        }
        if (await _db.UserBlocks.AnyAsync(b => b.BlockerId == myId && b.BlockedId == userId))
        {
            return;
        }

        var requests = await _db.FriendRequests
            .Where(r => (r.FromUserId == myId && r.ToUserId == userId) || (r.FromUserId == userId && r.ToUserId == myId))
            .ToListAsync();
        _db.FriendRequests.RemoveRange(requests);

        _db.UserBlocks.Add(new UserBlock { BlockerId = myId, BlockedId = userId, CreatedAtUtc = DateTime.UtcNow });

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return;
        }

        await _notifier.FriendsChangedAsync([myId, userId]);
    }

    public async Task UnblockAsync(Guid myId, Guid userId)
    {
        var block = await _db.UserBlocks.FirstOrDefaultAsync(b => b.BlockerId == myId && b.BlockedId == userId)
                    ?? throw new NotFoundException("This user is not blocked.");

        _db.UserBlocks.Remove(block);
        await _db.SaveChangesAsync();

        await _notifier.FriendsChangedAsync([myId]);
    }
}
