using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.SignalR.Client;
using NEText.Api.Dtos;
using NEText.Api.Tests.Infrastructure;

namespace NEText.Api.Tests;

public class LinkPreviewTests(ApiFactory factory) : ApiTestBase(factory)
{
    private async Task<(TestUser Me, TestUser Friend, ConversationDto Chat)> ChatAsync()
    {
        var me = await CreateUserAsync("me");
        var friend = await CreateUserAsync("friend");
        await MakeFriendsAsync(me, friend);
        return (me, friend, await StartChatAsync(me, friend));
    }

    private static async Task<MessageDto> WaitForMessageAsync(TestUser user, Guid conversationId, Guid messageId, Func<MessageDto, bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (true)
        {
            var messages = await GetAsync<List<MessageDto>>(user, $"/api/conversations/{conversationId}/messages");
            var message = messages.Single(m => m.Id == messageId);
            if (condition(message) || DateTime.UtcNow > deadline)
            {
                return message;
            }
            await Task.Delay(100);
        }
    }

    [Fact]
    public async Task A_link_gets_a_preview_that_is_pushed_to_the_chat()
    {
        var (me, friend, chat) = await ChatAsync();
        await using var hub = await ConnectToHubAsync(friend);
        var updated = new TaskCompletionSource<MessageDto>();
        hub.On<MessageDto>("MessageUpdated", m =>
        {
            if (m.LinkPreview is not null)
            {
                updated.TrySetResult(m);
            }
        });

        var sent = await SendAsync(me, chat.Id, $"read this: https://{FakeLinkPreviewFetcher.Host}/great-article!");
        Assert.Null(sent.LinkPreview);

        var pushed = await updated.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(sent.Id, pushed.Id);
        var preview = pushed.LinkPreview!;
        Assert.Equal($"https://{FakeLinkPreviewFetcher.Host}/great-article", preview.Url);
        Assert.Equal("Title of great-article", preview.Title);
        Assert.Equal("A page used in tests", preview.Description);
        Assert.Equal("Preview Test", preview.SiteName);

        var image = await Anonymous().GetAsync(preview.ImageUrl);
        Assert.Equal(HttpStatusCode.OK, image.StatusCode);
        Assert.Equal("image/png", image.Content.Headers.ContentType?.MediaType);
        Assert.Equal((480, 252), TestImages.SizeOf(await image.Content.ReadAsByteArrayAsync()));

        var listed = await WaitForMessageAsync(me, chat.Id, sent.Id, m => m.LinkPreview is not null);
        Assert.Equal("Title of great-article", listed.LinkPreview!.Title);
    }

    [Fact]
    public async Task Pages_without_metadata_get_no_preview()
    {
        var (me, _, chat) = await ChatAsync();
        var withPreview = await SendAsync(me, chat.Id, $"https://{FakeLinkPreviewFetcher.Host}/empty");
        var marker = await SendAsync(me, chat.Id, $"https://{FakeLinkPreviewFetcher.Host}/after");

        await WaitForMessageAsync(me, chat.Id, marker.Id, m => m.LinkPreview is not null);

        var listed = await WaitForMessageAsync(me, chat.Id, withPreview.Id, _ => true);
        Assert.Null(listed.LinkPreview);
    }

    [Fact]
    public async Task Editing_away_the_link_removes_the_preview_and_deleting_removes_the_image()
    {
        var (me, _, chat) = await ChatAsync();
        var sent = await SendAsync(me, chat.Id, $"https://{FakeLinkPreviewFetcher.Host}/first");
        var withPreview = await WaitForMessageAsync(me, chat.Id, sent.Id, m => m.LinkPreview is not null);
        var firstImage = withPreview.LinkPreview!.ImageUrl!;

        await me.Client.PutAsJsonAsync($"/api/messages/{sent.Id}", new { text = $"now https://{FakeLinkPreviewFetcher.Host}/second" });
        var changed = await WaitForMessageAsync(me, chat.Id, sent.Id, m => m.LinkPreview?.Title == "Title of second");
        Assert.Equal("Title of second", changed.LinkPreview!.Title);
        Assert.Equal(HttpStatusCode.NotFound, (await Anonymous().GetAsync(firstImage)).StatusCode);

        var noLink = await ReadAsync<MessageDto>(await me.Client.PutAsJsonAsync($"/api/messages/{sent.Id}", new { text = "no link anymore" }));
        Assert.Null(noLink.LinkPreview);

        var again = await SendAsync(me, chat.Id, $"https://{FakeLinkPreviewFetcher.Host}/third");
        var third = await WaitForMessageAsync(me, chat.Id, again.Id, m => m.LinkPreview is not null);
        await me.Client.DeleteAsync($"/api/messages/{again.Id}");
        Assert.Equal(HttpStatusCode.NotFound, (await Anonymous().GetAsync(third.LinkPreview!.ImageUrl)).StatusCode);
    }
}
