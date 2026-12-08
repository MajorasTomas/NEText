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
    private readonly IAccountService _account;

    public AvatarsController(IAccountService account)
    {
        _account = account;
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id)
    {
        var content = await _account.OpenAvatarAsync(id)
            ?? throw new NotFoundException("Profile picture not found.");

        Response.Headers.CacheControl = "public, max-age=31536000, immutable";
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(content, "image/jpeg");
    }
}
