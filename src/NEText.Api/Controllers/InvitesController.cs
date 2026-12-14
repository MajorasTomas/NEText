using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NEText.Api.Auth;
using NEText.Api.Dtos;
using NEText.Api.Services;

namespace NEText.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/invites")]
public class InvitesController : ControllerBase
{
    private readonly IGroupService _groups;

    public InvitesController(IGroupService groups)
    {
        _groups = groups;
    }

    [HttpGet("{code}")]
    public async Task<ActionResult<InvitePreviewDto>> Preview(string code)
    {
        return Ok(await _groups.PreviewInviteAsync(User.GetUserId(), code));
    }

    [HttpPost("{code}/join")]
    public async Task<ActionResult<ConversationDto>> Join(string code)
    {
        var (group, joined) = await _groups.JoinByInviteAsync(User.GetUserId(), code);
        return joined ? StatusCode(StatusCodes.Status201Created, group) : Ok(group);
    }
}
