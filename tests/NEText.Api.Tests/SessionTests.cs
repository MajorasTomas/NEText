using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using NEText.Api.Dtos;
using NEText.Api.Tests.Infrastructure;

namespace NEText.Api.Tests;

public class SessionTests(ApiFactory factory) : ApiTestBase(factory)
{
    private async Task<LoginResponse> LoginAsync(TestUser user)
    {
        return await ReadAsync<LoginResponse>(
            await Anonymous().PostAsJsonAsync("/api/auth/login", new { email = user.Email, password = user.Password }));
    }

    private Task<HttpResponseMessage> RefreshAsync(string refreshToken) =>
        Anonymous().PostAsJsonAsync("/api/auth/refresh", new { refreshToken });

    private async Task<HttpStatusCode> MeStatusAsync(string accessToken)
    {
        var client = Anonymous();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return (await client.GetAsync("/api/auth/me")).StatusCode;
    }

    [Fact]
    public async Task Login_returns_a_short_access_token_and_a_long_refresh_token()
    {
        var user = await CreateUserAsync();

        var session = await LoginAsync(user);

        Assert.InRange(session.ExpiresAtUtc, DateTime.UtcNow.AddMinutes(14), DateTime.UtcNow.AddMinutes(16));
        Assert.InRange(session.RefreshTokenExpiresAtUtc, DateTime.UtcNow.AddDays(29), DateTime.UtcNow.AddDays(31));
        Assert.False(string.IsNullOrWhiteSpace(session.RefreshToken));
    }

    [Fact]
    public async Task Refresh_returns_new_tokens_that_work()
    {
        var user = await CreateUserAsync();
        var session = await LoginAsync(user);

        var renewed = await ReadAsync<LoginResponse>(await RefreshAsync(session.RefreshToken));

        Assert.NotEqual(session.RefreshToken, renewed.RefreshToken);
        Assert.Equal(user.Id, renewed.User.Id);
        Assert.Equal(HttpStatusCode.OK, await MeStatusAsync(renewed.AccessToken));
        Assert.Equal(HttpStatusCode.OK, (await RefreshAsync(renewed.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task Refresh_with_an_unknown_token_returns_401()
    {
        await ReadProblemAsync(await RefreshAsync("not-a-real-token"), HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task A_used_refresh_token_only_works_again_during_a_short_grace_period()
    {
        var user = await CreateUserAsync();
        var session = await LoginAsync(user);
        await ReadAsync<LoginResponse>(await RefreshAsync(session.RefreshToken));

        Assert.Equal(HttpStatusCode.OK, (await RefreshAsync(session.RefreshToken)).StatusCode);

        Factory.WithDatabase(db =>
        {
            foreach (var token in db.RefreshTokens.Where(t => t.UserId == user.Id && t.RevokedAtUtc != null))
            {
                token.RevokedAtUtc = DateTime.UtcNow.AddMinutes(-5);
            }
            return db.SaveChanges();
        });

        await ReadProblemAsync(await RefreshAsync(session.RefreshToken), HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Logout_revokes_the_refresh_token()
    {
        var user = await CreateUserAsync();
        var session = await LoginAsync(user);

        await EnsureStatusAsync(await Anonymous().PostAsJsonAsync("/api/auth/logout", new { refreshToken = session.RefreshToken }), HttpStatusCode.NoContent);

        await ReadProblemAsync(await RefreshAsync(session.RefreshToken), HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Refresh_tokens_are_stored_as_hashes()
    {
        var user = await CreateUserAsync();
        var session = await LoginAsync(user);

        var hashes = Factory.WithDatabase(db => db.RefreshTokens.Where(t => t.UserId == user.Id).Select(t => t.TokenHash).ToList());

        Assert.NotEmpty(hashes);
        Assert.DoesNotContain(session.RefreshToken, hashes);
    }
}
