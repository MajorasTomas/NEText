using System.ComponentModel.DataAnnotations;

namespace NEText.Api.Dtos;

public record ChangeUsernameRequest(
    [Required, MinLength(3), MaxLength(32)]
    [RegularExpression("^[a-zA-Z0-9_.]+$", ErrorMessage = "Username may only contain letters, digits, '_' and '.'.")]
    string Username
);

public record ChangePasswordRequest(
    [Required] string CurrentPassword,
    [Required, MinLength(8), MaxLength(100)] string NewPassword
);

public record DeleteAccountRequest(
    [Required] string Password
);

public class UploadAvatarRequest
{
    [Required(ErrorMessage = "Choose a picture to upload.")]
    public IFormFile? Image { get; set; }
}

public record BlockedUserDto(UserDto User, DateTime BlockedAtUtc);
