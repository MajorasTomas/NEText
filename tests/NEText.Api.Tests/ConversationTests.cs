using System.Net;
using System.Net.Http.Json;
using NEText.Api.Dtos;
using NEText.Api.Entities;
using NEText.Api.Tests.Infrastructure;

namespace NEText.Api.Tests;

public class ConversationTests(ApiFactory factory) : ApiTestBase(factory)
{
    private async Task<(TestUser Me, TestUser Friend, ConversationDto Chat)> FriendsWithChatAsync()
    {
        var me = await CreateUserAsync("me");
        var friend = await CreateUserAsync("friend");
        await MakeFriendsAsync(me, friend);
        return (me, friend, await StartChatAsync(me, friend));
    }

    [Fact]
    public async Task Starting_a_chat_with_a_non_friend_returns_403()
    {
        var me = await CreateUserAsync();
        var stranger = await CreateUserAsync("stranger");

        var response = await me.Client.PostAsJsonAsync("/api/conversations", new { userId = stranger.Id });

        await ReadProblemAsync(response, HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Starting_a_chat_with_yourself_returns_400()
    {
        var me = await CreateUserAsync();

        var response = await me.Client.PostAsJsonAsync("/api/conversations", new { userId = me.Id });

        await ReadProblemAsync(response, HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Starting_a_chat_twice_returns_the_same_conversation()
    {
        var me = await CreateUserAsync();
        var friend = await CreateUserAsync("friend");
        await MakeFriendsAsync(me, friend);

        var first = await me.Client.PostAsJsonAsync("/api/conversations", new { userId = friend.Id });
        var second = await friend.Client.PostAsJsonAsync("/api/conversations", new { userId = me.Id });

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        var chat = await ReadAsync<ConversationDto>(first);
        Assert.Equal(chat.Id, (await ReadAsync<ConversationDto>(second)).Id);
        Assert.Equal(ConversationType.Direct, chat.Type);
        Assert.Equal(friend.Id, chat.OtherUser?.Id);
    }

    [Fact]
    public async Task Users_outside_a_conversation_get_404()
    {
        var (_, _, chat) = await FriendsWithChatAsync();
        var outsider = await CreateUserAsync("outsider");

        await ReadProblemAsync(await outsider.Client.GetAsync($"/api/conversations/{chat.Id}"), HttpStatusCode.NotFound);
        await ReadProblemAsync(await outsider.Client.GetAsync($"/api/conversations/{chat.Id}/messages"), HttpStatusCode.NotFound);
        await ReadProblemAsync(
            await outsider.Client.PostAsJsonAsync($"/api/conversations/{chat.Id}/messages", new { text = "hi" }),
            HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Sent_message_is_returned_newest_first_and_updates_the_conversation_preview()
    {
        var (me, friend, chat) = await FriendsWithChatAsync();

        await SendAsync(me, chat.Id, "first");
        var second = await SendAsync(friend, chat.Id, "  second  ");

        var messages = await GetAsync<List<MessageDto>>(me, $"/api/conversations/{chat.Id}/messages");
        Assert.Equal(["second", "first"], messages.Select(m => m.Text));
        Assert.Equal(friend.Username, second.SenderUsername);
        var preview = (await GetAsync<List<ConversationDto>>(me, "/api/conversations")).Single(c => c.Id == chat.Id);
        Assert.Equal(second.Id, preview.LastMessage?.Id);
    }

    [Fact]
    public async Task Empty_or_whitespace_messages_are_rejected()
    {
        var (me, _, chat) = await FriendsWithChatAsync();

        var response = await me.Client.PostAsJsonAsync($"/api/conversations/{chat.Id}/messages", new { text = "   " });

        await ReadProblemAsync(response, HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Pagination_with_before_and_limit_walks_back_through_history()
    {
        var (me, _, chat) = await FriendsWithChatAsync();
        for (var i = 1; i <= 5; i++)
        {
            await SendAsync(me, chat.Id, $"message {i}");
        }

        var page1 = await GetAsync<List<MessageDto>>(me, $"/api/conversations/{chat.Id}/messages?limit=2");
        var page2 = await GetAsync<List<MessageDto>>(me, $"/api/conversations/{chat.Id}/messages?limit=2&before={page1[^1].Id}");
        var page3 = await GetAsync<List<MessageDto>>(me, $"/api/conversations/{chat.Id}/messages?limit=2&before={page2[^1].Id}");

        Assert.Equal(["message 5", "message 4"], page1.Select(m => m.Text));
        Assert.Equal(["message 3", "message 2"], page2.Select(m => m.Text));
        Assert.Equal(["message 1"], page3.Select(m => m.Text));
    }

    [Fact]
    public async Task Limit_outside_1_to_100_returns_400()
    {
        var (me, _, chat) = await FriendsWithChatAsync();

        await ReadProblemAsync(await me.Client.GetAsync($"/api/conversations/{chat.Id}/messages?limit=0"), HttpStatusCode.BadRequest);
        await ReadProblemAsync(await me.Client.GetAsync($"/api/conversations/{chat.Id}/messages?limit=101"), HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Unread_count_grows_for_the_receiver_and_resets_when_read()
    {
        var (me, friend, chat) = await FriendsWithChatAsync();
        await SendAsync(me, chat.Id, "one");
        await SendAsync(me, chat.Id, "two");

        Assert.Equal(2, (await GetAsync<ConversationDto>(friend, $"/api/conversations/{chat.Id}")).UnreadCount);
        Assert.Equal(0, (await GetAsync<ConversationDto>(me, $"/api/conversations/{chat.Id}")).UnreadCount);
        Assert.Equal(2, (await GetAsync<List<MessageDto>>(friend, $"/api/conversations/{chat.Id}/messages?unreadOnly=true")).Count);

        await EnsureStatusAsync(await friend.Client.PostAsync($"/api/conversations/{chat.Id}/read", null), HttpStatusCode.NoContent);

        Assert.Equal(0, (await GetAsync<ConversationDto>(friend, $"/api/conversations/{chat.Id}")).UnreadCount);
        Assert.Empty(await GetAsync<List<MessageDto>>(friend, $"/api/conversations/{chat.Id}/messages?unreadOnly=true"));
    }

    [Fact]
    public async Task After_unfriending_the_chat_stays_readable_but_new_messages_are_forbidden()
    {
        var (me, friend, chat) = await FriendsWithChatAsync();
        await SendAsync(me, chat.Id, "before unfriending");
        await me.Client.DeleteAsync($"/api/friends/{friend.Id}");

        var response = await friend.Client.PostAsJsonAsync($"/api/conversations/{chat.Id}/messages", new { text = "hello?" });

        await ReadProblemAsync(response, HttpStatusCode.Forbidden);
        Assert.Single(await GetAsync<List<MessageDto>>(friend, $"/api/conversations/{chat.Id}/messages"));
    }

    [Fact]
    public async Task Conversation_list_can_be_filtered_by_type()
    {
        var (me, friend, chat) = await FriendsWithChatAsync();
        var group = await CreateGroupAsync(me, "filter group", friend);

        var direct = await GetAsync<List<ConversationDto>>(me, "/api/conversations?type=Direct");
        var groups = await GetAsync<List<ConversationDto>>(me, "/api/conversations?type=Group");

        Assert.Equal([chat.Id], direct.Select(c => c.Id));
        Assert.Equal([group.Id], groups.Select(c => c.Id));
    }
}
