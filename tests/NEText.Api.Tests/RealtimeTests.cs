using System.Net.Http.Json;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using NEText.Api.Dtos;
using NEText.Api.Tests.Infrastructure;

namespace NEText.Api.Tests;

public class RealtimeTests(ApiFactory factory) : ApiTestBase(factory)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task Participants_receive_new_messages_and_outsiders_do_not()
    {
        var sender = await CreateUserAsync("sender");
        var receiver = await CreateUserAsync("receiver");
        var outsider = await CreateUserAsync("outsider");
        await MakeFriendsAsync(sender, receiver);
        var chat = await StartChatAsync(sender, receiver);

        await using var receiverHub = await ConnectToHubAsync(receiver);
        await using var outsiderHub = await ConnectToHubAsync(outsider);
        var received = new TaskCompletionSource<MessageDto>();
        var outsiderGotSomething = false;
        receiverHub.On<MessageDto>("MessageCreated", m => received.TrySetResult(m));
        outsiderHub.On<MessageDto>("MessageCreated", _ => outsiderGotSomething = true);

        var sent = await SendAsync(sender, chat.Id, "real-time hello");

        var pushed = await received.Task.WaitAsync(Timeout);
        Assert.Equal(sent.Id, pushed.Id);
        Assert.Equal("real-time hello", pushed.Text);
        await Task.Delay(300);
        Assert.False(outsiderGotSomething);
    }

    [Fact]
    public async Task Edits_and_deletes_are_pushed_as_message_updates()
    {
        var sender = await CreateUserAsync("sender");
        var receiver = await CreateUserAsync("receiver");
        await MakeFriendsAsync(sender, receiver);
        var chat = await StartChatAsync(sender, receiver);
        var message = await SendAsync(sender, chat.Id, "draft");

        await using var hub = await ConnectToHubAsync(receiver);
        var updates = new List<MessageDto>();
        var gotTwo = new TaskCompletionSource();
        hub.On<MessageDto>("MessageUpdated", m =>
        {
            lock (updates)
            {
                updates.Add(m);
                if (updates.Count == 2) gotTwo.TrySetResult();
            }
        });

        await sender.Client.PutAsJsonAsync($"/api/messages/{message.Id}", new { text = "final" });
        await sender.Client.DeleteAsync($"/api/messages/{message.Id}");

        await gotTwo.Task.WaitAsync(Timeout);
        Assert.Equal("final", updates[0].Text);
        Assert.True(updates[1].IsDeleted);
    }

    [Fact]
    public async Task Friend_requests_notify_both_users()
    {
        var sender = await CreateUserAsync("sender");
        var receiver = await CreateUserAsync("receiver");
        await using var senderHub = await ConnectToHubAsync(sender);
        await using var receiverHub = await ConnectToHubAsync(receiver);
        var senderNotified = new TaskCompletionSource();
        var receiverNotified = new TaskCompletionSource();
        senderHub.On("FriendsChanged", () => senderNotified.TrySetResult());
        receiverHub.On("FriendsChanged", () => receiverNotified.TrySetResult());

        await sender.Client.PostAsJsonAsync("/api/friend-requests", new { toUserId = receiver.Id });

        await Task.WhenAll(senderNotified.Task, receiverNotified.Task).WaitAsync(Timeout);
    }

    [Fact]
    public async Task Being_added_to_a_group_notifies_the_new_member()
    {
        var admin = await CreateUserAsync("admin");
        var member = await CreateUserAsync("member");
        await MakeFriendsAsync(admin, member);
        await using var memberHub = await ConnectToHubAsync(member);
        var notified = new TaskCompletionSource();
        memberHub.On("ConversationsChanged", () => notified.TrySetResult());

        await CreateGroupAsync(admin, "surprise group", member);

        await notified.Task.WaitAsync(Timeout);
    }

    [Fact]
    public async Task Connecting_without_a_token_is_rejected()
    {
        var server = Factory.Server;
        await using var connection = new HubConnectionBuilder()
            .WithUrl(new Uri(server.BaseAddress, "hubs/chat"), options =>
            {
                options.HttpMessageHandlerFactory = _ => server.CreateHandler();
                options.Transports = HttpTransportType.LongPolling;
            })
            .Build();

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => connection.StartAsync());

        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, error.StatusCode);
    }
}
