using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using NEText.Api.Dtos;
using NEText.Api.Tests.Infrastructure;

namespace NEText.Api.Tests;

public class ReplyAndSearchTests(ApiFactory factory) : ApiTestBase(factory)
{
    private async Task<(TestUser Me, TestUser Friend, ConversationDto Chat)> ChatAsync()
    {
        var me = await CreateUserAsync("me");
        var friend = await CreateUserAsync("friend");
        await MakeFriendsAsync(me, friend);
        return (me, friend, await StartChatAsync(me, friend));
    }

    private static Task<HttpResponseMessage> ReplyAsync(TestUser user, Guid conversationId, string text, Guid replyTo) =>
        user.Client.PostAsJsonAsync($"/api/conversations/{conversationId}/messages", new { text, replyToMessageId = replyTo });

    [Fact]
    public async Task A_reply_shows_a_preview_of_the_original_message()
    {
        var (me, friend, chat) = await ChatAsync();
        var question = await SendAsync(me, chat.Id, "pizza tonight?");

        var reply = await ReadAsync<MessageDto>(await ReplyAsync(friend, chat.Id, "yes!", question.Id));

        Assert.NotNull(reply.ReplyTo);
        Assert.Equal(question.Id, reply.ReplyTo.Id);
        Assert.Equal(me.Id, reply.ReplyTo.SenderId);
        Assert.Equal(me.Username, reply.ReplyTo.SenderUsername);
        Assert.Equal("pizza tonight?", reply.ReplyTo.Text);
        var listed = await GetAsync<List<MessageDto>>(me, $"/api/conversations/{chat.Id}/messages");
        Assert.Equal(question.Id, listed.Single(m => m.Id == reply.Id).ReplyTo!.Id);
        Assert.Null(listed.Single(m => m.Id == question.Id).ReplyTo);
    }

    [Fact]
    public async Task Deleting_the_original_keeps_the_reply_but_hides_the_text()
    {
        var (me, friend, chat) = await ChatAsync();
        var original = await SendAsync(me, chat.Id, "secret");
        var reply = await ReadAsync<MessageDto>(await ReplyAsync(friend, chat.Id, "ok", original.Id));

        await me.Client.DeleteAsync($"/api/messages/{original.Id}");

        var listed = await GetAsync<List<MessageDto>>(friend, $"/api/conversations/{chat.Id}/messages");
        var preview = listed.Single(m => m.Id == reply.Id).ReplyTo!;
        Assert.True(preview.IsDeleted);
        Assert.Null(preview.Text);
    }

    [Fact]
    public async Task You_can_only_reply_to_live_messages_from_the_same_chat()
    {
        var (me, friend, chat) = await ChatAsync();
        var other = await CreateUserAsync("other");
        await MakeFriendsAsync(me, other);
        var otherChat = await StartChatAsync(me, other);
        var elsewhere = await SendAsync(me, otherChat.Id, "different chat");
        var deleted = await SendAsync(me, chat.Id, "gone");
        await me.Client.DeleteAsync($"/api/messages/{deleted.Id}");

        await ReadProblemAsync(await ReplyAsync(friend, chat.Id, "hm", elsewhere.Id), HttpStatusCode.BadRequest);
        await ReadProblemAsync(await ReplyAsync(friend, chat.Id, "hm", deleted.Id), HttpStatusCode.BadRequest);
        await ReadProblemAsync(await ReplyAsync(friend, chat.Id, "hm", Guid.NewGuid()), HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Photos_and_voice_messages_can_be_replies_and_be_replied_to()
    {
        var (me, friend, chat) = await ChatAsync();
        var text = await SendAsync(me, chat.Id, "send me a photo");

        var form = new MultipartFormDataContent();
        var image = new ByteArrayContent(TestImages.Create(40, 30));
        image.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(image, "images", "cat.png");
        form.Add(new StringContent(text.Id.ToString()), "replyToMessageId");
        var photo = await ReadAsync<MessageDto>(await friend.Client.PostAsync($"/api/conversations/{chat.Id}/messages/images", form));
        Assert.Equal(text.Id, photo.ReplyTo!.Id);

        var voiceForm = new MultipartFormDataContent();
        var recording = new byte[500];
        new byte[] { 0x1A, 0x45, 0xDF, 0xA3 }.CopyTo(recording, 0);
        voiceForm.Add(new ByteArrayContent(recording), "audio", "voice.webm");
        voiceForm.Add(new StringContent(photo.Id.ToString()), "replyToMessageId");
        var voice = await ReadAsync<MessageDto>(await me.Client.PostAsync($"/api/conversations/{chat.Id}/messages/voice", voiceForm));
        Assert.Equal(photo.Id, voice.ReplyTo!.Id);
        Assert.Equal(1, voice.ReplyTo.AttachmentCount);
        Assert.False(voice.ReplyTo.IsVoice);

        var answer = await ReadAsync<MessageDto>(await ReplyAsync(friend, chat.Id, "nice voice", voice.Id));
        Assert.True(answer.ReplyTo!.IsVoice);
    }

    [Fact]
    public async Task Search_finds_matching_messages_newest_first_ignoring_case()
    {
        var (me, friend, chat) = await ChatAsync();
        var first = await SendAsync(me, chat.Id, "Meeting at the Library");
        await SendAsync(friend, chat.Id, "unrelated");
        var second = await SendAsync(friend, chat.Id, "library is closed");
        var deleted = await SendAsync(me, chat.Id, "library deleted");
        await me.Client.DeleteAsync($"/api/messages/{deleted.Id}");

        var found = await GetAsync<List<MessageDto>>(friend, $"/api/conversations/{chat.Id}/messages/search?q=LIBRARY");

        Assert.Equal([second.Id, first.Id], found.Select(m => m.Id));
    }

    [Fact]
    public async Task Search_stays_inside_the_conversation_and_treats_wildcards_as_text()
    {
        var (me, friend, chat) = await ChatAsync();
        var other = await CreateUserAsync("other");
        await MakeFriendsAsync(me, other);
        var otherChat = await StartChatAsync(me, other);
        await SendAsync(me, otherChat.Id, "100% done");
        var match = await SendAsync(me, chat.Id, "100% done");
        await SendAsync(me, chat.Id, "1000 done");

        var found = await GetAsync<List<MessageDto>>(me, $"/api/conversations/{chat.Id}/messages/search?q={Uri.EscapeDataString("0%")}");

        Assert.Equal([match.Id], found.Select(m => m.Id));
    }

    [Fact]
    public async Task Search_needs_two_characters_and_membership()
    {
        var (me, _, chat) = await ChatAsync();
        var outsider = await CreateUserAsync("outsider");

        await ReadProblemAsync(await me.Client.GetAsync($"/api/conversations/{chat.Id}/messages/search?q=a"), HttpStatusCode.BadRequest);
        await ReadProblemAsync(await me.Client.GetAsync($"/api/conversations/{chat.Id}/messages/search?q=%20%20a%20"), HttpStatusCode.BadRequest);
        await ReadProblemAsync(await outsider.Client.GetAsync($"/api/conversations/{chat.Id}/messages/search?q=hello"), HttpStatusCode.NotFound);
    }
}
