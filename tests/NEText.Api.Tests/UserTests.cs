using System.Net;
using NEText.Api.Dtos;
using NEText.Api.Tests.Infrastructure;

namespace NEText.Api.Tests;

public class UserTests(ApiFactory factory) : ApiTestBase(factory)
{
    [Fact]
    public async Task Search_finds_users_by_part_of_the_username_ignoring_case()
    {
        var me = await CreateUserAsync();
        var target = await CreateUserAsync("findme");

        var results = await GetAsync<List<UserDto>>(me, $"/api/users/search?q={target.Username[7..].ToUpperInvariant()}");

        Assert.Contains(results, u => u.Id == target.Id);
    }

    [Fact]
    public async Task Search_with_a_too_short_query_returns_400()
    {
        var me = await CreateUserAsync();

        var response = await me.Client.GetAsync("/api/users/search?q=a");

        await ReadProblemAsync(response, HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Get_user_returns_public_profile_without_email()
    {
        var me = await CreateUserAsync();
        var other = await CreateUserAsync();

        var json = await (await me.Client.GetAsync($"/api/users/{other.Id}")).Content.ReadAsStringAsync();

        Assert.Contains(other.Username, json);
        Assert.DoesNotContain("email", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Get_unknown_user_returns_404()
    {
        var me = await CreateUserAsync();

        var response = await me.Client.GetAsync($"/api/users/{Guid.NewGuid()}");

        await ReadProblemAsync(response, HttpStatusCode.NotFound);
    }
}
