using System.Net;
using System.Net.Http.Json;
using NEText.Api.Dtos;
using NEText.Api.Tests.Infrastructure;

namespace NEText.Api.Tests;

public class BlockTests(ApiFactory factory) : ApiTestBase(factory)
{
    private static Task<HttpResponseMessage> BlockAsync(TestUser me, TestUser other) =>
        me.Client.PutAsync($"/api/blocks/{other.Id}", null);

    private static Task<HttpResponseMessage> SendRequestAsync(TestUser from, TestUser to) =>
        from.Client.PostAsJsonAsync("/api/friend-requests", new { toUserId = to.Id });

    [Fact]
    public async Task Blocking_ends_the_friendship_and_shows_up_in_my_block_list()
    {
        var me = await CreateUserAsync();
        var friend = await CreateUserAsync("friend");
        await MakeFriendsAsync(me, friend);

        await EnsureStatusAsync(await BlockAsync(me, friend), HttpStatusCode.NoContent);

        Assert.Empty(await GetAsync<List<FriendDto>>(me, "/api/friends"));
        Assert.Empty(await GetAsync<List<FriendDto>>(friend, "/api/friends"));
        var blocked = await GetAsync<List<BlockedUserDto>>(me, "/api/blocks");
        Assert.Equal(friend.Id, blocked.Single().User.Id);
    }

    [Fact]
    public async Task Blocking_removes_pending_friend_requests()
    {
        var me = await CreateUserAsync();
        var pest = await CreateUserAsync("pest");
        await SendRequestAsync(pest, me);

        await BlockAsync(me, pest);

        Assert.Empty(await GetAsync<List<FriendRequestDto>>(me, "/api/friend-requests/incoming"));
    }

    [Fact]
    public async Task A_blocked_user_cannot_find_or_befriend_the_blocker()
    {
        var me = await CreateUserAsync("blocker");
        var blocked = await CreateUserAsync("blocked");
        await BlockAsync(me, blocked);

        Assert.Empty(await GetAsync<List<UserDto>>(blocked, $"/api/users/search?q={me.Username}"));
        await ReadProblemAsync(await blocked.Client.GetAsync($"/api/users/{me.Id}"), HttpStatusCode.NotFound);
        await ReadProblemAsync(await SendRequestAsync(blocked, me), HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task The_blocker_can_still_find_the_blocked_user_but_must_unblock_to_befriend()
    {
        var me = await CreateUserAsync("blocker");
        var blocked = await CreateUserAsync("blocked");
        await BlockAsync(me, blocked);

        Assert.Single(await GetAsync<List<UserDto>>(me, $"/api/users/search?q={blocked.Username}"));
        var problem = await ReadProblemAsync(await SendRequestAsync(me, blocked), HttpStatusCode.Forbidden);
        Assert.Equal("You blocked this user. Unblock them first.", problem.Detail);
    }

    [Fact]
    public async Task Neither_side_can_send_messages_in_their_old_chat()
    {
        var me = await CreateUserAsync();
        var friend = await CreateUserAsync("friend");
        await MakeFriendsAsync(me, friend);
        var chat = await StartChatAsync(me, friend);
        await SendAsync(friend, chat.Id, "before the block");

        await BlockAsync(me, friend);

        await ReadProblemAsync(await friend.Client.PostAsJsonAsync($"/api/conversations/{chat.Id}/messages", new { text = "hello?" }), HttpStatusCode.Forbidden);
        await ReadProblemAsync(await me.Client.PostAsJsonAsync($"/api/conversations/{chat.Id}/messages", new { text = "bye" }), HttpStatusCode.Forbidden);
        Assert.Single(await GetAsync<List<MessageDto>>(me, $"/api/conversations/{chat.Id}/messages"));
    }

    [Fact]
    public async Task Blocking_twice_is_harmless()
    {
        var me = await CreateUserAsync();
        var other = await CreateUserAsync();

        await EnsureStatusAsync(await BlockAsync(me, other), HttpStatusCode.NoContent);
        await EnsureStatusAsync(await BlockAsync(me, other), HttpStatusCode.NoContent);

        Assert.Single(await GetAsync<List<BlockedUserDto>>(me, "/api/blocks"));
    }

    [Fact]
    public async Task Blocking_yourself_or_an_unknown_user_fails()
    {
        var me = await CreateUserAsync();

        await ReadProblemAsync(await me.Client.PutAsync($"/api/blocks/{me.Id}", null), HttpStatusCode.BadRequest);
        await ReadProblemAsync(await me.Client.PutAsync($"/api/blocks/{Guid.NewGuid()}", null), HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Unblocking_allows_friend_requests_again_but_does_not_restore_the_friendship()
    {
        var me = await CreateUserAsync();
        var other = await CreateUserAsync();
        await MakeFriendsAsync(me, other);
        await BlockAsync(me, other);

        await EnsureStatusAsync(await me.Client.DeleteAsync($"/api/blocks/{other.Id}"), HttpStatusCode.NoContent);

        Assert.Empty(await GetAsync<List<BlockedUserDto>>(me, "/api/blocks"));
        Assert.Empty(await GetAsync<List<FriendDto>>(me, "/api/friends"));
        await EnsureStatusAsync(await SendRequestAsync(other, me), HttpStatusCode.Created);
    }

    [Fact]
    public async Task Unblocking_someone_who_is_not_blocked_returns_404()
    {
        var me = await CreateUserAsync();
        var other = await CreateUserAsync();

        await ReadProblemAsync(await me.Client.DeleteAsync($"/api/blocks/{other.Id}"), HttpStatusCode.NotFound);
    }
}
