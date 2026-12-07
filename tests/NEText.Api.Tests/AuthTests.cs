using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using NEText.Api.Dtos;
using NEText.Api.Tests.Infrastructure;

namespace NEText.Api.Tests;

public class AuthTests(ApiFactory factory) : ApiTestBase(factory)
{
    [Fact]
    public async Task Register_returns_201_and_stores_username_and_email_in_lowercase()
    {
        var username = $"Reg_{Guid.NewGuid():N}"[..20];
        var client = Anonymous();

        var response = await client.PostAsJsonAsync("/api/auth/register",
            new { email = $"{username}@Test.Local", username, password = "password123" });

        var user = await ReadAsync<UserDto>(response);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(username.ToLowerInvariant(), user.Username);
        Assert.EndsWith($"/api/users/{user.Id}", response.Headers.Location?.ToString(), StringComparison.OrdinalIgnoreCase);

        var login = await client.PostAsJsonAsync("/api/auth/login",
            new { email = $"{username}@test.local".ToUpperInvariant(), password = "password123" });
        Assert.Equal($"{username}@test.local".ToLowerInvariant(), (await ReadAsync<LoginResponse>(login)).User.Email);
    }

    [Fact]
    public async Task Register_with_a_taken_username_returns_409()
    {
        var existing = await CreateUserAsync();

        var response = await Anonymous().PostAsJsonAsync("/api/auth/register",
            new { email = $"other_{Guid.NewGuid():N}@test.local", username = existing.Username, password = "password123" });

        var problem = await ReadProblemAsync(response, HttpStatusCode.Conflict);
        Assert.Equal("Username is already taken.", problem.Detail);
    }

    [Fact]
    public async Task Register_with_invalid_data_returns_400_with_errors_per_field()
    {
        var response = await Anonymous().PostAsJsonAsync("/api/auth/register",
            new { email = "not-an-email", username = "a b", password = "short" });

        await EnsureStatusAsync(response, HttpStatusCode.BadRequest);
        var errors = (await response.Content.ReadFromJsonAsync<ValidationProblemDetails>(Json))!.Errors;
        Assert.Contains("Email", errors.Keys);
        Assert.Contains("Username", errors.Keys);
        Assert.Contains("Password", errors.Keys);
    }

    [Fact]
    public async Task Passwords_are_stored_hashed_not_as_plain_text()
    {
        var user = await CreateUserAsync();

        var hash = Factory.WithDatabase(db => db.Users.Single(u => u.Id == user.Id).PasswordHash);

        Assert.NotEqual(user.Password, hash);
        Assert.DoesNotContain(user.Password, hash);
    }

    [Fact]
    public async Task Login_with_a_wrong_password_returns_401()
    {
        var user = await CreateUserAsync();

        var response = await Anonymous().PostAsJsonAsync("/api/auth/login", new { email = user.Email, password = "wrong-password" });

        var problem = await ReadProblemAsync(response, HttpStatusCode.Unauthorized);
        Assert.Equal("Invalid email or password.", problem.Detail);
    }

    [Fact]
    public async Task Login_token_identifies_the_user_on_me()
    {
        var user = await CreateUserAsync();

        var me = await GetAsync<CurrentUserDto>(user, "/api/auth/me");

        Assert.Equal(user.Id, me.Id);
        Assert.Equal(user.Username, me.Username);
    }

    [Fact]
    public async Task Me_without_a_token_returns_401_problem_details()
    {
        var response = await Anonymous().GetAsync("/api/auth/me");

        await ReadProblemAsync(response, HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task A_tampered_token_is_rejected()
    {
        var user = await CreateUserAsync();
        var client = Anonymous();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", user.Token[..^4] + "AAAA");

        var response = await client.GetAsync("/api/auth/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
