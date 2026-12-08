using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Components.Server.ProtectedBrowserStorage;
using NEText.Web.Models;

namespace NEText.Web.Services;

public class SessionManager
{
    public const string StorageKey = "netext-session";
    public const string HttpClientName = "api";

    private static readonly TimeSpan RefreshMargin = TimeSpan.FromSeconds(60);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly AuthState _auth;
    private readonly HttpClient _http;
    private readonly ProtectedLocalStorage _storage;
    private readonly SemaphoreSlim _lock = new(1, 1);

    public SessionManager(AuthState auth, IHttpClientFactory httpClientFactory, ProtectedLocalStorage storage)
    {
        _auth = auth;
        _http = httpClientFactory.CreateClient(HttpClientName);
        _storage = storage;
    }

    public async Task<string?> GetAccessTokenAsync()
    {
        var session = _auth.Session;
        if (session is null)
        {
            return null;
        }
        if (IsFresh(session))
        {
            return session.AccessToken;
        }
        return await RefreshAsync(session.AccessToken);
    }

    public async Task<string?> RefreshAsync(string rejectedAccessToken)
    {
        await _lock.WaitAsync();
        try
        {
            var session = _auth.Session;
            if (session is null)
            {
                return null;
            }
            if (session.AccessToken != rejectedAccessToken)
            {
                return session.AccessToken;
            }

            var saved = await ReadSavedSessionAsync();
            if (saved is not null && saved.User.Id == session.User.Id && saved.AccessToken != rejectedAccessToken && IsFresh(saved))
            {
                _auth.SignIn(saved);
                return saved.AccessToken;
            }

            using var response = await _http.PostAsJsonAsync("api/auth/refresh", new { refreshToken = session.RefreshToken });
            if (response.IsSuccessStatusCode)
            {
                var renewed = (await response.Content.ReadFromJsonAsync<LoginResponse>(Json))!;
                _auth.SignIn(renewed);
                return renewed.AccessToken;
            }
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.BadRequest)
            {
                _auth.SignOut();
            }
            return null;
        }
        catch (HttpRequestException)
        {
            return null;
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task LogOutAsync()
    {
        var session = _auth.Session;
        _auth.SignOut();
        if (session is null)
        {
            return;
        }
        try
        {
            using var response = await _http.PostAsJsonAsync("api/auth/logout", new { refreshToken = session.RefreshToken });
        }
        catch (HttpRequestException)
        {
        }
    }

    private static bool IsFresh(LoginResponse session) => session.ExpiresAtUtc - RefreshMargin > DateTime.UtcNow;

    private async Task<LoginResponse?> ReadSavedSessionAsync()
    {
        try
        {
            var saved = await _storage.GetAsync<LoginResponse>(StorageKey);
            return saved.Success ? saved.Value : null;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
