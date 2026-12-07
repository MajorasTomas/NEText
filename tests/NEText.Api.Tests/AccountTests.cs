using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using NEText.Api.Dtos;
using NEText.Api.Entities;
using NEText.Api.Tests.Infrastructure;

namespace NEText.Api.Tests;

public class AccountTests(ApiFactory factory) : ApiTestBase(factory)
{
    private static Task<HttpResponseMessage> DeleteAccountAsync(TestUser user, string password) =>
        user.Client.SendAsync(new HttpRequestMessage(HttpMethod.Delete, "/api/account")
        {
            Content = JsonContent.Create(new { password })
        });

    private Task<HttpResponseMessage> LoginAsync(string email, string password) =>
        Anonymous().PostAsJsonAsync("/api/auth/login", new { email, password });

    [Fact]
    public async Task Changing_username_is_visible_to_friends()
    {
        var me = await CreateUserAsync();
        var friend = await CreateUserAsync("friend");
        await MakeFriendsAsync(me, friend);
        var newName = $"Renamed_{Guid.NewGuid():N}"[..20];

        var updated = await ReadAsync<CurrentUserDto>(await me.Client.PutAsJsonAsync("/api/account/username", new { username = newName }));

        Assert.Equal(newName.ToLowerInvariant(), updated.Username);
        Assert.Equal(newName.ToLowerInvariant(), (await GetAsync<CurrentUserDto>(me, "/api/auth/me")).Username);
        Assert.Contains(await GetAsync<List<FriendDto>>(friend, "/api/friends"), f => f.Username == newName.ToLowerInvariant());
    }

    [Fact]
    public async Task Changing_username_to_a_taken_one_returns_409()
    {
        var me = await CreateUserAsync();
        var other = await CreateUserAsync();

        var response = await me.Client.PutAsJsonAsync("/api/account/username", new { username = other.Username });

        await ReadProblemAsync(response, HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Changing_username_to_an_invalid_one_returns_400()
    {
        var me = await CreateUserAsync();

        var response = await me.Client.PutAsJsonAsync("/api/account/username", new { username = "no spaces!" });

        await ReadProblemAsync(response, HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Changing_password_requires_the_current_password()
    {
        var me = await CreateUserAsync();

        var response = await me.Client.PutAsJsonAsync("/api/account/password",
            new { currentPassword = "wrong-password", newPassword = "new-password-123" });

        var problem = await ReadProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.Equal("Current password is incorrect.", problem.Detail);
    }

    [Fact]
    public async Task Changing_password_logs_out_every_other_session()
    {
        var me = await CreateUserAsync();
        var otherDevice = await ReadAsync<LoginResponse>(await LoginAsync(me.Email, me.Password));

        var fresh = await ReadAsync<LoginResponse>(await me.Client.PutAsJsonAsync("/api/account/password",
            new { currentPassword = me.Password, newPassword = "new-password-123" }));

        Assert.Equal(HttpStatusCode.Unauthorized, (await me.Client.GetAsync("/api/auth/me")).StatusCode);
        var otherClient = Anonymous();
        otherClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", otherDevice.AccessToken);
        Assert.Equal(HttpStatusCode.Unauthorized, (await otherClient.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await Anonymous().PostAsJsonAsync("/api/auth/refresh", new { refreshToken = otherDevice.RefreshToken })).StatusCode);

        var freshClient = Anonymous();
        freshClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", fresh.AccessToken);
        Assert.Equal(HttpStatusCode.OK, (await freshClient.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(me.Email, me.Password)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(me.Email, "new-password-123")).StatusCode);
    }

    [Fact]
    public async Task Deleting_the_account_requires_the_password()
    {
        var me = await CreateUserAsync();

        await ReadProblemAsync(await DeleteAccountAsync(me, "wrong-password"), HttpStatusCode.BadRequest);
        Assert.Equal(HttpStatusCode.OK, (await me.Client.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task A_deleted_account_cannot_be_used_or_found_and_frees_its_username_and_email()
    {
        var me = await CreateUserAsync();
        var searcher = await CreateUserAsync();

        await EnsureStatusAsync(await DeleteAccountAsync(me, me.Password), HttpStatusCode.NoContent);

        Assert.Equal(HttpStatusCode.Unauthorized, (await me.Client.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(me.Email, me.Password)).StatusCode);
        Assert.Empty(await GetAsync<List<UserDto>>(searcher, $"/api/users/search?q={me.Username}"));
        await ReadProblemAsync(await searcher.Client.GetAsync($"/api/users/{me.Id}"), HttpStatusCode.NotFound);

        var again = await Anonymous().PostAsJsonAsync("/api/auth/register",
            new { email = me.Email, username = me.Username, password = "password123" });
        Assert.Equal(HttpStatusCode.Created, again.StatusCode);
    }

    [Fact]
    public async Task Deleting_the_account_keeps_chat_history_for_others_and_hands_over_groups()
    {
        var me = await CreateUserAsync("leaver");
        var friend = await CreateUserAsync("friend");
        var member = await CreateUserAsync("member");
        await MakeFriendsAsync(me, friend);
        await MakeFriendsAsync(me, member);
        var chat = await StartChatAsync(me, friend);
        await SendAsync(me, chat.Id, "goodbye");
        var group = await CreateGroupAsync(me, "my group", friend, member);

        await EnsureStatusAsync(await DeleteAccountAsync(me, me.Password), HttpStatusCode.NoContent);

        Assert.Empty(await GetAsync<List<FriendDto>>(friend, "/api/friends"));
        var history = await GetAsync<List<MessageDto>>(friend, $"/api/conversations/{chat.Id}/messages");
        Assert.Equal("goodbye", history.Single().Text);
        Assert.StartsWith("deleted-user-", history.Single().SenderUsername);
        var members = await GetAsync<List<GroupMemberDto>>(friend, $"/api/groups/{group.Id}/members");
        Assert.Equal(2, members.Count);
        Assert.Single(members, m => m.Role == ParticipantRole.Admin);
    }
}
