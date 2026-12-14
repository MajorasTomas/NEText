using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;
using NEText.Api.Errors;
using NEText.Api.Services;
using NEText.Api.Storage;

namespace NEText.Api.Controllers;

[ApiController]
[AllowAnonymous]
[Route("api/attachments")]
public class AttachmentsController : ControllerBase
{
    private readonly IAttachmentService _attachments;
    private readonly AttachmentUrlSigner _signer;

    public AttachmentsController(IAttachmentService attachments, AttachmentUrlSigner signer)
    {
        _attachments = attachments;
        _signer = signer;
    }

    [HttpGet("{id:guid}/content")]
    public Task<IActionResult> Content(Guid id, [FromQuery] long expires, [FromQuery] string? sig) =>
        ServeAsync(id, AttachmentUrlSigner.Full, expires, sig);

    [HttpGet("{id:guid}/thumbnail")]
    public Task<IActionResult> Thumbnail(Guid id, [FromQuery] long expires, [FromQuery] string? sig) =>
        ServeAsync(id, AttachmentUrlSigner.Thumbnail, expires, sig);

    private async Task<IActionResult> ServeAsync(Guid id, string variant, long expires, string? sig)
    {
        if (!_signer.IsValid(id, variant, expires, sig))
        {
            throw new ForbiddenException("This link is invalid or has expired.");
        }

        var file = await _attachments.OpenAsync(id, variant)
            ?? throw new NotFoundException("File not found.");

        Response.Headers.CacheControl = $"private, max-age={(int)_signer.TimeLeft(expires).TotalSeconds}";
        Response.Headers.XContentTypeOptions = "nosniff";
        var inline = AttachmentService.IsImage(file.ContentType) || AttachmentService.IsAudio(file.ContentType);
        Response.Headers.ContentDisposition = new ContentDispositionHeaderValue(inline ? "inline" : "attachment") { FileNameStar = file.FileName }.ToString();
        Response.Headers.ContentSecurityPolicy = "default-src 'none'; sandbox";
        return File(file.Content, file.ContentType, enableRangeProcessing: true);
    }
}
