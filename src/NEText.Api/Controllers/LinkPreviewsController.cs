using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NEText.Api.Errors;
using NEText.Api.LinkPreviews;

namespace NEText.Api.Controllers;

[ApiController]
[AllowAnonymous]
[Route("api/link-previews")]
public class LinkPreviewsController : ControllerBase
{
    private readonly LinkPreviewService _previews;

    public LinkPreviewsController(LinkPreviewService previews)
    {
        _previews = previews;
    }

    [HttpGet("{id:guid}/image")]
    public async Task<IActionResult> Image(Guid id)
    {
        var image = await _previews.OpenImageAsync(id)
            ?? throw new NotFoundException("Preview image not found.");

        Response.Headers.CacheControl = "public, max-age=86400";
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(image.Content, image.ContentType);
    }
}
