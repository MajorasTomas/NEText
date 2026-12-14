using System.Net.Http.Json;
using Microsoft.AspNetCore.SignalR.Client;
using NEText.Api.Dtos;
using NEText.Api.Tests.Infrastructure;

namespace NEText.Api.Tests;

public class MentionTests(ApiFactory factory) : ApiTestBase(factory)
{
    private async Task<(TestUser Admin, TestUser Ann, TestUser Ben, ConversationDto Group)> GroupAsync()
    {
        var admin = await CreateUserAsync("admin");
        var ann = await CreateUserAsync("ann");
        var ben = await CreateUserAsync("ben");
        await MakeFriendsAsync(admin, ann);
        await MakeFriendsAsync(admin, ben);
        return (admin, ann, ben, await CreateGroupAsync(admin, "team", ann, ben));
    }

    [Fact]
    public async Task Mentioned_members_are_listed_on_the_message()
    {
        var (admin, ann, ben, group) = await GroupAsync();
        var outsider = await CreateUserAsync("outsider");

        var message = await SendAsync(admin, group.Id,
            $"@{ann.Username.ToUpperInvariant()}, can you check? also @{outsider.Username} and @{admin.Username}");

        var mention = Assert.Single(message.Mentions);
        Assert.Equal(ann.Id, mention.UserId);
        Assert.Equal(ann.Username, mention.Username);
        var seenByBen = (await GetAsync<List<MessageDto>>(ben, $"/api/conversations/{group.Id}/messages")).Single();
        Assert.Equal([ann.Id], seenByBen.Mentions.Select(m => m.UserId));
    }

    [Fact]
    public async Task Email_addresses_are_not_mentions()
    {
        var (admin, ann, _, group) = await GroupAsync();

        var message = await SendAsync(admin, group.Id, $"write to me@{ann.Username}");

        Assert.Empty(message.Mentions);
    }

    [Fact]
    public async Task Editing_updates_the_mentions()
    {
        var (admin, ann, ben, group) = await GroupAsync();
        var message = await SendAsync(admin, group.Id, $"hey @{ann.Username}");

        var edited = await ReadAsync<MessageDto>(
            await admin.Client.PutAsJsonAsync($"/api/messages/{message.Id}", new { text = $"hey @{ben.Username}" }));

        Assert.Equal([ben.Id], edited.Mentions.Select(m => m.UserId));
    }

    [Fact]
    public async Task The_realtime_message_carries_the_mention()
    {
        var (admin, ann, _, group) = await GroupAsync();
        await using var hub = await ConnectToHubAsync(ann);
        var received = new TaskCompletionSource<MessageDto>();
        hub.On<MessageDto>("MessageCreated", m => received.TrySetResult(m));

        await SendAsync(admin, group.Id, $"@{ann.Username} ping");

        var message = await received.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Contains(message.Mentions, m => m.UserId == ann.Id);
    }
}
