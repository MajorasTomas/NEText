using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NEText.Api.Auth;
using NEText.Api.Dtos;
using NEText.Api.Services;

namespace NEText.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/account")]
public class AccountController : ControllerBase
{
    private readonly IAccountService _account;

    public AccountController(IAccountService account)
    {
        _account = account;
    }

    [HttpPut("username")]
    public async Task<ActionResult<CurrentUserDto>> ChangeUsername([FromBody] ChangeUsernameRequest request)
    {
        return Ok(await _account.ChangeUsernameAsync(User.GetUserId(), request.Username));
    }

    [HttpPut("password")]
    public async Task<ActionResult<LoginResponse>> ChangePassword([FromBody] ChangePasswordRequest request)
    {
        return Ok(await _account.ChangePasswordAsync(User.GetUserId(), request.CurrentPassword, request.NewPassword));
    }

    [HttpPut("avatar")]
    [RequestSizeLimit(MaxAvatarRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxAvatarRequestBytes)]
    public async Task<ActionResult<CurrentUserDto>> UploadAvatar([FromForm] UploadAvatarRequest request)
    {
        return Ok(await _account.SetAvatarAsync(User.GetUserId(), request.Image!));
    }

    [HttpDelete("avatar")]
    public async Task<ActionResult<CurrentUserDto>> RemoveAvatar()
    {
        return Ok(await _account.RemoveAvatarAsync(User.GetUserId()));
    }

    [HttpDelete]
    public async Task<IActionResult> Delete([FromBody] DeleteAccountRequest request)
    {
        await _account.DeleteAsync(User.GetUserId(), request.Password);
        return NoContent();
    }

    private const long MaxAvatarRequestBytes = AccountService.MaxAvatarBytes + 1024 * 1024;
}
