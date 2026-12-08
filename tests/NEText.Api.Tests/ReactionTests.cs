using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.SignalR.Client;
using NEText.Api.Dtos;
using NEText.Api.Tests.Infrastructure;

namespace NEText.Api.Tests;

public class ReactionTests(ApiFactory factory) : ApiTestBase(factory)
{
    private async Task<(TestUser Me, TestUser Friend, ConversationDto Chat, MessageDto Message)> MessageAsync()
    {
        var me = await CreateUserAsync("me");
        var friend = await CreateUserAsync("friend");
        await MakeFriendsAsync(me, friend);
        var chat = await StartChatAsync(me, friend);
        return (me, friend, chat, await SendAsync(friend, chat.Id, "look"));
    }

    private static Task<HttpResponseMessage> ReactAsync(TestUser user, Guid messageId, string emoji) =>
        user.Client.PutAsJsonAsync($"/api/messages/{messageId}/reaction", new { emoji });

    [Fact]
    public async Task A_reaction_is_visible_to_everyone_in_the_chat()
    {
        var (me, friend, chat, message) = await MessageAsync();

        var updated = await ReadAsync<MessageDto>(await ReactAsync(me, message.Id, "❤️"));

        var reaction = Assert.Single(updated.Reactions);
        Assert.Equal((me.Id, me.Username, "❤️"), (reaction.UserId, reaction.Username, reaction.Emoji));
        var seen = (await GetAsync<List<MessageDto>>(friend, $"/api/conversations/{chat.Id}/messages")).Single();
        Assert.Equal("❤️", Assert.Single(seen.Reactions).Emoji);
    }

    [Fact]
    public async Task Each_person_has_one_reaction_and_can_change_it()
    {
        var (me, friend, _, message) = await MessageAsync();

        await ReactAsync(me, message.Id, "👍");
        await ReactAsync(friend, message.Id, "😂");
        var updated = await ReadAsync<MessageDto>(await ReactAsync(me, message.Id, "😮"));

        Assert.Equal(2, updated.Reactions.Count);
        Assert.Equal("😮", updated.Reactions.Single(r => r.UserId == me.Id).Emoji);
        Assert.Equal("😂", updated.Reactions.Single(r => r.UserId == friend.Id).Emoji);
    }

    [Fact]
    public async Task A_reaction_can_be_removed()
    {
        var (me, _, _, message) = await MessageAsync();
        await ReactAsync(me, message.Id, "👍");

        var updated = await ReadAsync<MessageDto>(await me.Client.DeleteAsync($"/api/messages/{message.Id}/reaction"));

        Assert.Empty(updated.Reactions);
    }

    [Fact]
    public async Task Images_can_get_reactions()
    {
        var (me, friend, chat, _) = await MessageAsync();
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(TestImages.Create(20, 20));
        file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(file, "images", "photo.png");
        var photo = await ReadAsync<MessageDto>(await friend.Client.PostAsync($"/api/conversations/{chat.Id}/messages/images", form));

        var updated = await ReadAsync<MessageDto>(await ReactAsync(me, photo.Id, "😮"));

        Assert.Single(updated.Attachments);
        Assert.Equal("😮", Assert.Single(updated.Reactions).Emoji);
    }

    [Fact]
    public async Task Only_the_offered_emoji_are_allowed()
    {
        var (me, _, _, message) = await MessageAsync();

        var problem = await ReadProblemAsync(await ReactAsync(me, message.Id, "🍕"), HttpStatusCode.BadRequest);

        Assert.Contains("👍", problem.Detail);
    }

    [Fact]
    public async Task Outsiders_cannot_react()
    {
        var (_, _, _, message) = await MessageAsync();
        var outsider = await CreateUserAsync("outsider");

        Assert.Equal(HttpStatusCode.NotFound, (await ReactAsync(outsider, message.Id, "👍")).StatusCode);
    }

    [Fact]
    public async Task Deleted_messages_lose_their_reactions_and_cannot_get_new_ones()
    {
        var (me, friend, chat, message) = await MessageAsync();
        await ReactAsync(me, message.Id, "👍");

        await friend.Client.DeleteAsync($"/api/messages/{message.Id}");

        Assert.Empty((await GetAsync<List<MessageDto>>(me, $"/api/conversations/{chat.Id}/messages")).Single().Reactions);
        await ReadProblemAsync(await ReactAsync(me, message.Id, "😢"), HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Reactions_are_pushed_live_as_message_updates()
    {
        var (me, friend, _, message) = await MessageAsync();
        await using var hub = await ConnectToHubAsync(friend);
        var pushed = new TaskCompletionSource<MessageDto>();
        hub.On<MessageDto>("MessageUpdated", m => pushed.TrySetResult(m));

        await ReactAsync(me, message.Id, "❤️");

        var update = await pushed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("❤️", Assert.Single(update.Reactions).Emoji);
    }
}
