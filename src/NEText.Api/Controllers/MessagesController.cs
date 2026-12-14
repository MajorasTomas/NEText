using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NEText.Api.Auth;
using NEText.Api.Dtos;
using NEText.Api.Services;

namespace NEText.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/messages")]
public class MessagesController : ControllerBase
{
    private readonly IConversationService _conversations;

    public MessagesController(IConversationService conversations)
    {
        _conversations = conversations;
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<MessageDto>> Edit(Guid id, [FromBody] EditMessageRequest request)
    {
        return Ok(await _conversations.EditMessageAsync(User.GetUserId(), id, request.Text));
    }

    [HttpPut("{id:guid}/reaction")]
    public async Task<ActionResult<MessageDto>> React(Guid id, [FromBody] SetReactionRequest request)
    {
        return Ok(await _conversations.SetReactionAsync(User.GetUserId(), id, request.Emoji));
    }

    [HttpDelete("{id:guid}/reaction")]
    public async Task<ActionResult<MessageDto>> RemoveReaction(Guid id)
    {
        return Ok(await _conversations.RemoveReactionAsync(User.GetUserId(), id));
    }

    [HttpPut("{id:guid}/pin")]
    public async Task<ActionResult<MessageDto>> Pin(Guid id)
    {
        return Ok(await _conversations.PinAsync(User.GetUserId(), id));
    }

    [HttpDelete("{id:guid}/pin")]
    public async Task<ActionResult<MessageDto>> Unpin(Guid id)
    {
        return Ok(await _conversations.UnpinAsync(User.GetUserId(), id));
    }

    [HttpPost("{id:guid}/forward")]
    public async Task<ActionResult<MessageDto>> Forward(Guid id, [FromBody] ForwardMessageRequest request)
    {
        var message = await _conversations.ForwardAsync(User.GetUserId(), id, request.ConversationId!.Value);
        return StatusCode(StatusCodes.Status201Created, message);
    }

    [HttpPut("{id:guid}/vote")]
    public async Task<ActionResult<MessageDto>> Vote(Guid id, [FromBody] VoteRequest request)
    {
        return Ok(await _conversations.VoteAsync(User.GetUserId(), id, request.OptionIds));
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id)
    {
        await _conversations.DeleteMessageAsync(User.GetUserId(), id);
        return NoContent();
    }
}
