using NEText.Web.Models;

namespace NEText.Web.Services;

public class AuthState
{
    public LoginResponse? Session { get; private set; }

    public string? Token => Session?.AccessToken;
    public CurrentUserDto? User => Session?.User;

    public bool IsLoggedIn => Session is not null && DateTime.UtcNow < Session.RefreshTokenExpiresAtUtc;

    public event Action? Changed;

    public void SignIn(LoginResponse login)
    {
        Session = login;
        Changed?.Invoke();
    }

    public void UpdateUser(CurrentUserDto user)
    {
        if (Session is null)
        {
            return;
        }
        Session = Session with { User = user };
        Changed?.Invoke();
    }

    public void SignOut()
    {
        Session = null;
        Changed?.Invoke();
    }
}
