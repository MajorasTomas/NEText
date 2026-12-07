using System.Net;
using System.Net.Http.Json;
using NEText.Api.Dtos;
using NEText.Api.Entities;
using NEText.Api.Tests.Infrastructure;

namespace NEText.Api.Tests;

public class FriendTests(ApiFactory factory) : ApiTestBase(factory)
{
    private static Task<HttpResponseMessage> SendRequestAsync(TestUser from, TestUser to) =>
        from.Client.PostAsJsonAsync("/api/friend-requests", new { toUserId = to.Id });

    [Fact]
    public async Task Sent_request_shows_up_as_incoming_for_receiver_and_outgoing_for_sender()
    {
        var sender = await CreateUserAsync("sender");
        var receiver = await CreateUserAsync("receiver");

        var response = await SendRequestAsync(sender, receiver);

        var request = await ReadAsync<FriendRequestDto>(response);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(FriendRequestStatus.Pending, request.Status);
        Assert.Contains(await GetAsync<List<FriendRequestDto>>(receiver, "/api/friend-requests/incoming"), r => r.Id == request.Id);
        Assert.Contains(await GetAsync<List<FriendRequestDto>>(sender, "/api/friend-requests/outgoing"), r => r.Id == request.Id);
        Assert.Empty(await GetAsync<List<FriendRequestDto>>(sender, "/api/friend-requests/incoming"));
    }

    [Fact]
    public async Task Sending_a_request_to_yourself_returns_400()
    {
        var me = await CreateUserAsync();

        await ReadProblemAsync(await SendRequestAsync(me, me), HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Sending_to_an_unknown_user_returns_404()
    {
        var me = await CreateUserAsync();

        var response = await me.Client.PostAsJsonAsync("/api/friend-requests", new { toUserId = Guid.NewGuid() });

        await ReadProblemAsync(response, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Sending_the_same_request_twice_returns_409()
    {
        var sender = await CreateUserAsync();
        var receiver = await CreateUserAsync();
        await SendRequestAsync(sender, receiver);

        var problem = await ReadProblemAsync(await SendRequestAsync(sender, receiver), HttpStatusCode.Conflict);

        Assert.Equal("Friend request already sent.", problem.Detail);
    }

    [Fact]
    public async Task Sending_back_while_a_request_is_pending_returns_409_and_asks_to_accept()
    {
        var sender = await CreateUserAsync();
        var receiver = await CreateUserAsync();
        await SendRequestAsync(sender, receiver);

        var problem = await ReadProblemAsync(await SendRequestAsync(receiver, sender), HttpStatusCode.Conflict);

        Assert.Contains("Accept it instead", problem.Detail);
    }

    [Fact]
    public async Task Accepting_makes_both_users_friends()
    {
        var sender = await CreateUserAsync();
        var receiver = await CreateUserAsync();

        await MakeFriendsAsync(sender, receiver);

        Assert.Contains(await GetAsync<List<FriendDto>>(sender, "/api/friends"), f => f.UserId == receiver.Id);
        Assert.Contains(await GetAsync<List<FriendDto>>(receiver, "/api/friends"), f => f.UserId == sender.Id);
        Assert.Empty(await GetAsync<List<FriendRequestDto>>(receiver, "/api/friend-requests/incoming"));
    }

    [Fact]
    public async Task Only_the_receiver_can_accept_a_request()
    {
        var sender = await CreateUserAsync();
        var receiver = await CreateUserAsync();
        var request = await ReadAsync<FriendRequestDto>(await SendRequestAsync(sender, receiver));

        var response = await sender.Client.PostAsync($"/api/friend-requests/{request.Id}/accept", null);

        await ReadProblemAsync(response, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_declined_request_disappears_and_can_be_sent_again()
    {
        var sender = await CreateUserAsync();
        var receiver = await CreateUserAsync();
        var request = await ReadAsync<FriendRequestDto>(await SendRequestAsync(sender, receiver));

        await EnsureStatusAsync(await receiver.Client.PostAsync($"/api/friend-requests/{request.Id}/decline", null), HttpStatusCode.NoContent);

        Assert.Empty(await GetAsync<List<FriendRequestDto>>(receiver, "/api/friend-requests/incoming"));
        Assert.Empty(await GetAsync<List<FriendRequestDto>>(sender, "/api/friend-requests/outgoing"));
        await EnsureStatusAsync(await SendRequestAsync(sender, receiver), HttpStatusCode.Created);
    }

    [Fact]
    public async Task Accepting_an_already_handled_request_returns_409()
    {
        var sender = await CreateUserAsync();
        var receiver = await CreateUserAsync();
        var request = await ReadAsync<FriendRequestDto>(await SendRequestAsync(sender, receiver));
        await receiver.Client.PostAsync($"/api/friend-requests/{request.Id}/decline", null);

        var response = await receiver.Client.PostAsync($"/api/friend-requests/{request.Id}/accept", null);

        await ReadProblemAsync(response, HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task The_sender_can_cancel_a_pending_request()
    {
        var sender = await CreateUserAsync();
        var receiver = await CreateUserAsync();
        var request = await ReadAsync<FriendRequestDto>(await SendRequestAsync(sender, receiver));

        await EnsureStatusAsync(await sender.Client.DeleteAsync($"/api/friend-requests/{request.Id}"), HttpStatusCode.NoContent);

        Assert.Empty(await GetAsync<List<FriendRequestDto>>(receiver, "/api/friend-requests/incoming"));
    }

    [Fact]
    public async Task Removing_a_friend_ends_the_friendship_for_both()
    {
        var me = await CreateUserAsync();
        var friend = await CreateUserAsync();
        await MakeFriendsAsync(me, friend);

        await EnsureStatusAsync(await me.Client.DeleteAsync($"/api/friends/{friend.Id}"), HttpStatusCode.NoContent);

        Assert.Empty(await GetAsync<List<FriendDto>>(me, "/api/friends"));
        Assert.Empty(await GetAsync<List<FriendDto>>(friend, "/api/friends"));
        await ReadProblemAsync(await me.Client.DeleteAsync($"/api/friends/{friend.Id}"), HttpStatusCode.NotFound);
    }
}
