using NEText.Api.Dtos;

namespace NEText.Api.Services;

public interface IBlockService
{
    Task<List<BlockedUserDto>> GetBlockedAsync(Guid myId);

    Task BlockAsync(Guid myId, Guid userId);

    Task UnblockAsync(Guid myId, Guid userId);
}
