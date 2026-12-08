using NEText.Api.Dtos;
using NEText.Api.Tests.Infrastructure;
using Microsoft.AspNetCore.SignalR.Client;

namespace NEText.Api.Tests;

public class ReadReceiptTests(ApiFactory factory) : ApiTestBase(factory)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task The_sender_sees_when_the_friend_has_read_the_chat()
    {
        var me = await CreateUserAsync("me");
        var friend = await CreateUserAsync("friend");
        await MakeFriendsAsync(me, friend);
        var chat = await StartChatAsync(me, friend);
        var message = await SendAsync(me, chat.Id, "did you see this?");

        var before = (await GetAsync<ConversationDto>(me, $"/api/conversations/{chat.Id}")).ReadReceipts.Single();
        Assert.Equal(friend.Id, before.UserId);
        Assert.Equal(friend.Username, before.Username);
        Assert.True(before.LastReadAtUtc is null || before.LastReadAtUtc < message.SentAtUtc);

        await friend.Client.PostAsync($"/api/conversations/{chat.Id}/read", null);

        var after = (await GetAsync<ConversationDto>(me, $"/api/conversations/{chat.Id}")).ReadReceipts.Single();
        Assert.True(after.LastReadAtUtc >= message.SentAtUtc);
    }

    [Fact]
    public async Task Group_receipts_list_every_other_member()
    {
        var admin = await CreateUserAsync("admin");
        var first = await CreateUserAsync("first");
        var second = await CreateUserAsync("second");
        await MakeFriendsAsync(admin, first);
        await MakeFriendsAsync(admin, second);
        var group = await CreateGroupAsync(admin, "readers", first, second);

        var receipts = (await GetAsync<ConversationDto>(admin, $"/api/conversations/{group.Id}")).ReadReceipts;

        Assert.Equal(new[] { first.Id, second.Id }.Order(), receipts.Select(r => r.UserId).Order());
    }

    [Fact]
    public async Task Reading_a_chat_is_pushed_to_the_other_participants()
    {
        var me = await CreateUserAsync("me");
        var friend = await CreateUserAsync("friend");
        await MakeFriendsAsync(me, friend);
        var chat = await StartChatAsync(me, friend);
        await SendAsync(me, chat.Id, "ping");

        await using var myHub = await ConnectToHubAsync(me);
        await using var friendHub = await ConnectToHubAsync(friend);
        var pushed = new TaskCompletionSource<ConversationReadDto>();
        var readerNotified = false;
        myHub.On<ConversationReadDto>("ConversationRead", read => pushed.TrySetResult(read));
        friendHub.On<ConversationReadDto>("ConversationRead", _ => readerNotified = true);

        await friend.Client.PostAsync($"/api/conversations/{chat.Id}/read", null);

        var read = await pushed.Task.WaitAsync(Timeout);
        Assert.Equal(chat.Id, read.ConversationId);
        Assert.Equal(friend.Id, read.UserId);
        await Task.Delay(300);
        Assert.False(readerNotified);
    }
}
