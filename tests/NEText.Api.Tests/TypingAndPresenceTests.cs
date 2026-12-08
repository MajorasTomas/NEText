using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using NEText.Api.Dtos;
using NEText.Api.Tests.Infrastructure;

namespace NEText.Api.Tests;

public class TypingAndPresenceTests(ApiFactory factory) : ApiTestBase(factory)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task Typing_is_shown_to_the_other_participants_only()
    {
        var me = await CreateUserAsync("me");
        var friend = await CreateUserAsync("friend");
        var outsider = await CreateUserAsync("outsider");
        await MakeFriendsAsync(me, friend);
        var chat = await StartChatAsync(me, friend);

        await using var myHub = await ConnectToHubAsync(me);
        await using var friendHub = await ConnectToHubAsync(friend);
        await using var outsiderHub = await ConnectToHubAsync(outsider);
        var typing = new TaskCompletionSource<TypingDto>();
        var someoneElseNotified = false;
        friendHub.On<TypingDto>("UserTyping", t => typing.TrySetResult(t));
        myHub.On<TypingDto>("UserTyping", _ => someoneElseNotified = true);
        outsiderHub.On<TypingDto>("UserTyping", _ => someoneElseNotified = true);

        await myHub.InvokeAsync("Typing", chat.Id);

        var pushed = await typing.Task.WaitAsync(Timeout);
        Assert.Equal(chat.Id, pushed.ConversationId);
        Assert.Equal(me.Id, pushed.UserId);
        Assert.Equal(me.Username, pushed.Username);
        await Task.Delay(300);
        Assert.False(someoneElseNotified);
    }

    [Fact]
    public async Task Typing_in_someone_elses_chat_is_rejected()
    {
        var me = await CreateUserAsync("me");
        var friend = await CreateUserAsync("friend");
        var outsider = await CreateUserAsync("outsider");
        await MakeFriendsAsync(me, friend);
        var chat = await StartChatAsync(me, friend);

        await using var outsiderHub = await ConnectToHubAsync(outsider);

        await Assert.ThrowsAsync<HubException>(() => outsiderHub.InvokeAsync("Typing", chat.Id));
    }

    [Fact]
    public async Task Friends_see_when_you_come_online_and_go_offline()
    {
        var me = await CreateUserAsync("me");
        var friend = await CreateUserAsync("friend");
        var stranger = await CreateUserAsync("stranger");
        await MakeFriendsAsync(me, friend);

        await using var friendHub = await ConnectToHubAsync(friend);
        await using var strangerHub = await ConnectToHubAsync(stranger);
        var online = new TaskCompletionSource<PresenceDto>();
        var offline = new TaskCompletionSource<PresenceDto>();
        var strangerNotified = false;
        friendHub.On<PresenceDto>("PresenceChanged", p =>
        {
            if (p.UserId == me.Id)
            {
                (p.IsOnline ? online : offline).TrySetResult(p);
            }
        });
        strangerHub.On<PresenceDto>("PresenceChanged", p => strangerNotified |= p.UserId == me.Id);

        var myHub = await ConnectToHubAsync(me);
        await online.Task.WaitAsync(Timeout);
        var whileOnline = await friendHub.InvokeAsync<List<PresenceDto>>("GetPresence");
        Assert.True(whileOnline.Single(p => p.UserId == me.Id).IsOnline);

        await myHub.DisposeAsync();
        var wentOffline = await offline.Task.WaitAsync(Timeout);
        Assert.NotNull(wentOffline.LastSeenAtUtc);

        var afterwards = await friendHub.InvokeAsync<List<PresenceDto>>("GetPresence");
        var mine = afterwards.Single(p => p.UserId == me.Id);
        Assert.False(mine.IsOnline);
        Assert.NotNull(mine.LastSeenAtUtc);
        Assert.False(strangerNotified);
    }

    [Fact]
    public async Task Two_tabs_count_as_one_online_user()
    {
        var me = await CreateUserAsync("me");
        var friend = await CreateUserAsync("friend");
        await MakeFriendsAsync(me, friend);
        await using var friendHub = await ConnectToHubAsync(friend);

        var firstTab = await ConnectToHubAsync(me);
        await using var secondTab = await ConnectToHubAsync(me);
        await firstTab.DisposeAsync();

        var presence = await friendHub.InvokeAsync<List<PresenceDto>>("GetPresence");
        Assert.True(presence.Single(p => p.UserId == me.Id).IsOnline);
    }

    [Fact]
    public async Task Presence_is_hidden_between_blocked_users()
    {
        var me = await CreateUserAsync("me");
        var friend = await CreateUserAsync("friend");
        await MakeFriendsAsync(me, friend);
        await StartChatAsync(me, friend);
        await friend.Client.PutAsync($"/api/blocks/{me.Id}", null);

        await using var myHub = await ConnectToHubAsync(me);
        await using var friendHub = await ConnectToHubAsync(friend);

        Assert.DoesNotContain(await myHub.InvokeAsync<List<PresenceDto>>("GetPresence"), p => p.UserId == friend.Id);
        Assert.DoesNotContain(await friendHub.InvokeAsync<List<PresenceDto>>("GetPresence"), p => p.UserId == me.Id);
    }
}
