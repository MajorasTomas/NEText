using Microsoft.EntityFrameworkCore;
using NEText.Api.Data;
using NEText.Api.Errors;
using NEText.Api.Storage;

namespace NEText.Api.Services;

public class AvatarService : IAvatarService
{
    public const long MaxBytes = 10 * 1024 * 1024;

    private readonly AppDbContext _db;
    private readonly IFileStorage _storage;
    private readonly ILogger<AvatarService> _logger;

    public AvatarService(AppDbContext db, IFileStorage storage, ILogger<AvatarService> logger)
    {
        _db = db;
        _storage = storage;
        _logger = logger;
    }

    public async Task<Guid> SaveAsync(IFormFile image)
    {
        if (image.Length == 0)
        {
            throw new BadRequestException("Empty files can't be uploaded.");
        }
        if (image.Length > MaxBytes)
        {
            throw new BadRequestException($"The picture is larger than {MaxBytes / 1024 / 1024} MB.");
        }

        using var buffer = new MemoryStream();
        await image.CopyToAsync(buffer);
        var avatar = ImageProcessor.CreateAvatar(buffer.ToArray());

        var avatarId = Guid.NewGuid();
        await _storage.SaveAsync(Avatars.StorageKey(avatarId), avatar);
        return avatarId;
    }

    public void Delete(Guid? avatarId)
    {
        if (avatarId is not Guid id)
        {
            return;
        }
        try
        {
            _storage.Delete(Avatars.StorageKey(id));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not delete avatar {AvatarId}", id);
        }
    }

    public async Task<Stream?> OpenAsync(Guid avatarId)
    {
        var inUse = await _db.Users.AnyAsync(u => u.AvatarId == avatarId && u.DeletedAtUtc == null)
                    || await _db.Conversations.AnyAsync(c => c.AvatarId == avatarId);
        return inUse ? _storage.OpenRead(Avatars.StorageKey(avatarId)) : null;
    }
}
