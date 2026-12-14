using System.Net;
using System.Net.Http.Json;
using NEText.Api.Dtos;
using NEText.Api.Tests.Infrastructure;

namespace NEText.Api.Tests;

public class PinAndMuteTests(ApiFactory factory) : ApiTestBase(factory)
{
    private async Task<(TestUser Me, TestUser Friend, ConversationDto Chat)> ChatAsync()
    {
        var me = await CreateUserAsync("me");
        var friend = await CreateUserAsync("friend");
        await MakeFriendsAsync(me, friend);
        return (me, friend, await StartChatAsync(me, friend));
    }

    [Fact]
    public async Task A_pinned_message_shows_for_everyone_in_the_chat()
    {
        var (me, friend, chat) = await ChatAsync();
        var older = await SendAsync(me, chat.Id, "address: Main St 1");
        var newer = await SendAsync(friend, chat.Id, "meeting at 5");

        var pinned = await ReadAsync<MessageDto>(await me.Client.PutAsync($"/api/messages/{older.Id}/pin", null));
        await friend.Client.PutAsync($"/api/messages/{newer.Id}/pin", null);

        Assert.NotNull(pinned.PinnedAtUtc);
        var seen = await GetAsync<ConversationDto>(friend, $"/api/conversations/{chat.Id}");
        Assert.Equal(2, seen.PinnedCount);
        Assert.Equal(newer.Id, seen.PinnedMessage!.Id);
        Assert.Equal("meeting at 5", seen.PinnedMessage.Text);
        var pins = await GetAsync<List<MessageDto>>(me, $"/api/conversations/{chat.Id}/pins");
        Assert.Equal([newer.Id, older.Id], pins.Select(m => m.Id));
    }

    [Fact]
    public async Task Unpinning_or_deleting_removes_the_pin()
    {
        var (me, friend, chat) = await ChatAsync();
        var first = await SendAsync(me, chat.Id, "first");
        var second = await SendAsync(me, chat.Id, "second");
        await me.Client.PutAsync($"/api/messages/{first.Id}/pin", null);
        await me.Client.PutAsync($"/api/messages/{second.Id}/pin", null);

        var unpinned = await ReadAsync<MessageDto>(await friend.Client.DeleteAsync($"/api/messages/{second.Id}/pin"));
        Assert.Null(unpinned.PinnedAtUtc);
        Assert.Equal(first.Id, (await GetAsync<ConversationDto>(me, $"/api/conversations/{chat.Id}")).PinnedMessage!.Id);

        await me.Client.DeleteAsync($"/api/messages/{first.Id}");
        var after = await GetAsync<ConversationDto>(me, $"/api/conversations/{chat.Id}");
        Assert.Null(after.PinnedMessage);
        Assert.Equal(0, after.PinnedCount);
        Assert.Empty(await GetAsync<List<MessageDto>>(me, $"/api/conversations/{chat.Id}/pins"));
    }

    [Fact]
    public async Task Outsiders_cannot_pin_and_deleted_messages_cannot_be_pinned()
    {
        var (me, _, chat) = await ChatAsync();
        var outsider = await CreateUserAsync("outsider");
        var message = await SendAsync(me, chat.Id, "hello");

        await ReadProblemAsync(await outsider.Client.PutAsync($"/api/messages/{message.Id}/pin", null), HttpStatusCode.NotFound);
        await ReadProblemAsync(await outsider.Client.GetAsync($"/api/conversations/{chat.Id}/pins"), HttpStatusCode.NotFound);

        await me.Client.DeleteAsync($"/api/messages/{message.Id}");
        await ReadProblemAsync(await me.Client.PutAsync($"/api/messages/{message.Id}/pin", null), HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Muting_is_personal_and_can_be_undone()
    {
        var (me, friend, chat) = await ChatAsync();

        var muted = await ReadAsync<ConversationDto>(await me.Client.PutAsJsonAsync($"/api/conversations/{chat.Id}/mute", new { minutes = 60 }));

        Assert.NotNull(muted.MutedUntilUtc);
        Assert.InRange(muted.MutedUntilUtc.Value, DateTime.UtcNow.AddMinutes(58), DateTime.UtcNow.AddMinutes(61));
        Assert.Null((await GetAsync<ConversationDto>(friend, $"/api/conversations/{chat.Id}")).MutedUntilUtc);

        var unmuted = await ReadAsync<ConversationDto>(await me.Client.DeleteAsync($"/api/conversations/{chat.Id}/mute"));
        Assert.Null(unmuted.MutedUntilUtc);
    }

    [Fact]
    public async Task Muting_without_minutes_lasts_until_turned_off()
    {
        var (me, _, chat) = await ChatAsync();

        var muted = await ReadAsync<ConversationDto>(await me.Client.PutAsJsonAsync($"/api/conversations/{chat.Id}/mute", new { }));

        Assert.Equal(9999, muted.MutedUntilUtc!.Value.Year);
        var listed = (await GetAsync<List<ConversationDto>>(me, "/api/conversations")).Single(c => c.Id == chat.Id);
        Assert.Equal(muted.MutedUntilUtc, listed.MutedUntilUtc);
    }

    [Fact]
    public async Task Mute_duration_is_validated()
    {
        var (me, _, chat) = await ChatAsync();
        var outsider = await CreateUserAsync("outsider");

        await ReadProblemAsync(await me.Client.PutAsJsonAsync($"/api/conversations/{chat.Id}/mute", new { minutes = 0 }), HttpStatusCode.BadRequest);
        await ReadProblemAsync(await outsider.Client.PutAsJsonAsync($"/api/conversations/{chat.Id}/mute", new { minutes = 5 }), HttpStatusCode.NotFound);
    }
}
