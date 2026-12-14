using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using NEText.Api.Dtos;
using NEText.Api.Tests.Infrastructure;

namespace NEText.Api.Tests;

public class ForwardTests(ApiFactory factory) : ApiTestBase(factory)
{
    private async Task<(TestUser Me, TestUser Ann, TestUser Ben, ConversationDto WithAnn, ConversationDto WithBen)> ChatsAsync()
    {
        var me = await CreateUserAsync("me");
        var ann = await CreateUserAsync("ann");
        var ben = await CreateUserAsync("ben");
        await MakeFriendsAsync(me, ann);
        await MakeFriendsAsync(me, ben);
        return (me, ann, ben, await StartChatAsync(me, ann), await StartChatAsync(me, ben));
    }

    private static Task<HttpResponseMessage> ForwardAsync(TestUser user, Guid messageId, Guid conversationId) =>
        user.Client.PostAsJsonAsync($"/api/messages/{messageId}/forward", new { conversationId });

    [Fact]
    public async Task Forwarding_copies_the_text_into_the_other_chat()
    {
        var (me, ann, ben, withAnn, withBen) = await ChatsAsync();
        var original = await SendAsync(ann, withAnn.Id, "party on friday!");

        var response = await ForwardAsync(me, original.Id, withBen.Id);

        await EnsureStatusAsync(response, HttpStatusCode.Created);
        var forwarded = await ReadAsync<MessageDto>(response);
        Assert.True(forwarded.IsForwarded);
        Assert.Equal("party on friday!", forwarded.Text);
        Assert.Equal(me.Id, forwarded.SenderId);
        Assert.Equal(withBen.Id, forwarded.ConversationId);
        var seenByBen = (await GetAsync<List<MessageDto>>(ben, $"/api/conversations/{withBen.Id}/messages")).Single();
        Assert.True(seenByBen.IsForwarded);
        Assert.False(original.IsForwarded);
    }

    [Fact]
    public async Task Forwarded_pictures_are_copies_that_survive_deleting_the_original()
    {
        var (me, _, _, withAnn, withBen) = await ChatsAsync();
        var form = new MultipartFormDataContent();
        var image = new ByteArrayContent(TestImages.Create(400, 300));
        image.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(image, "images", "cat.png");
        var original = await ReadAsync<MessageDto>(await me.Client.PostAsync($"/api/conversations/{withAnn.Id}/messages/images", form));

        var forwarded = await ReadAsync<MessageDto>(await ForwardAsync(me, original.Id, withBen.Id));
        await me.Client.DeleteAsync($"/api/messages/{original.Id}");

        var copy = Assert.Single(forwarded.Attachments);
        Assert.NotEqual(original.Attachments.Single().Id, copy.Id);
        Assert.Equal("cat.png", copy.FileName);
        Assert.Equal((400, 300), (copy.Width, copy.Height));
        Assert.Equal(HttpStatusCode.OK, (await Anonymous().GetAsync(copy.Url)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Anonymous().GetAsync(copy.ThumbnailUrl)).StatusCode);
    }

    [Fact]
    public async Task You_need_access_to_both_chats()
    {
        var (me, ann, _, withAnn, withBen) = await ChatsAsync();
        var stranger = await CreateUserAsync("stranger");
        await MakeFriendsAsync(ann, stranger);
        var annAndStranger = await StartChatAsync(ann, stranger);
        var secret = await SendAsync(ann, annAndStranger.Id, "secret");
        var mine = await SendAsync(me, withAnn.Id, "hi");

        await ReadProblemAsync(await ForwardAsync(me, secret.Id, withBen.Id), HttpStatusCode.NotFound);
        await ReadProblemAsync(await ForwardAsync(me, mine.Id, annAndStranger.Id), HttpStatusCode.NotFound);
        await ReadProblemAsync(await me.Client.PostAsJsonAsync($"/api/messages/{mine.Id}/forward", new { }), HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Deleted_messages_cannot_be_forwarded()
    {
        var (me, _, _, withAnn, withBen) = await ChatsAsync();
        var message = await SendAsync(me, withAnn.Id, "oops");
        await me.Client.DeleteAsync($"/api/messages/{message.Id}");

        await ReadProblemAsync(await ForwardAsync(me, message.Id, withBen.Id), HttpStatusCode.Conflict);
    }
}
