using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NEText.Api.Auth;
using NEText.Api.Dtos;
using NEText.Api.Services;

namespace NEText.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/blocks")]
public class BlocksController : ControllerBase
{
    private readonly IBlockService _blocks;

    public BlocksController(IBlockService blocks)
    {
        _blocks = blocks;
    }

    [HttpGet]
    public async Task<ActionResult<List<BlockedUserDto>>> GetAll()
    {
        return Ok(await _blocks.GetBlockedAsync(User.GetUserId()));
    }

    [HttpPut("{userId:guid}")]
    public async Task<IActionResult> Block(Guid userId)
    {
        await _blocks.BlockAsync(User.GetUserId(), userId);
        return NoContent();
    }

    [HttpDelete("{userId:guid}")]
    public async Task<IActionResult> Unblock(Guid userId)
    {
        await _blocks.UnblockAsync(User.GetUserId(), userId);
        return NoContent();
    }
}
