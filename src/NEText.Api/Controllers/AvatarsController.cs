using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NEText.Api.Errors;
using NEText.Api.Services;

namespace NEText.Api.Controllers;

[ApiController]
[AllowAnonymous]
[Route("api/avatars")]
public class AvatarsController : ControllerBase
{
    private readonly IAvatarService _avatars;

    public AvatarsController(IAvatarService avatars)
    {
        _avatars = avatars;
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id)
    {
        var content = await _avatars.OpenAsync(id)
            ?? throw new NotFoundException("Picture not found.");

        Response.Headers.CacheControl = "public, max-age=31536000, immutable";
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(content, "image/jpeg");
    }
}
