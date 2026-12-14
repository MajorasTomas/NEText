using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.SignalR.Client;
using NEText.Api.Dtos;
using NEText.Api.Tests.Infrastructure;

namespace NEText.Api.Tests;

public class PollTests(ApiFactory factory) : ApiTestBase(factory)
{
    private async Task<(TestUser Admin, TestUser Ann, TestUser Ben, ConversationDto Group)> GroupAsync()
    {
        var admin = await CreateUserAsync("admin");
        var ann = await CreateUserAsync("ann");
        var ben = await CreateUserAsync("ben");
        await MakeFriendsAsync(admin, ann);
        await MakeFriendsAsync(admin, ben);
        return (admin, ann, ben, await CreateGroupAsync(admin, "dinner", ann, ben));
    }

    private static Task<HttpResponseMessage> CreatePollAsync(TestUser user, Guid conversationId, string question, string[] options,
        bool allowMultiple = false) =>
        user.Client.PostAsJsonAsync($"/api/conversations/{conversationId}/polls", new { question, options, allowMultiple });

    private static Task<HttpResponseMessage> VoteAsync(TestUser user, Guid messageId, params Guid[] optionIds) =>
        user.Client.PutAsJsonAsync($"/api/messages/{messageId}/vote", new { optionIds });

    [Fact]
    public async Task Members_vote_and_everyone_sees_the_results()
    {
        var (admin, ann, ben, group) = await GroupAsync();
        var poll = await ReadAsync<MessageDto>(await CreatePollAsync(admin, group.Id, "Pizza or sushi?", [" Pizza ", "Sushi"]));

        Assert.Equal("Pizza or sushi?", poll.Text);
        Assert.NotNull(poll.Poll);
        Assert.False(poll.Poll.AllowMultiple);
        Assert.Equal(["Pizza", "Sushi"], poll.Poll.Options.Select(o => o.Text));
        var pizza = poll.Poll.Options[0].Id;
        var sushi = poll.Poll.Options[1].Id;

        await ReadAsync<MessageDto>(await VoteAsync(ann, poll.Id, pizza));
        var afterBen = await ReadAsync<MessageDto>(await VoteAsync(ben, poll.Id, sushi));
        Assert.Equal([ann.Id], afterBen.Poll!.Options[0].Voters.Select(v => v.UserId));
        Assert.Equal([ben.Id], afterBen.Poll.Options[1].Voters.Select(v => v.UserId));

        var changed = await ReadAsync<MessageDto>(await VoteAsync(ann, poll.Id, sushi));
        Assert.Empty(changed.Poll!.Options[0].Voters);
        Assert.Equal(2, changed.Poll.Options[1].Voters.Count);

        var cleared = await ReadAsync<MessageDto>(await VoteAsync(ann, poll.Id));
        Assert.Equal([ben.Id], cleared.Poll!.Options[1].Voters.Select(v => v.UserId));

        var listed = (await GetAsync<List<MessageDto>>(admin, $"/api/conversations/{group.Id}/messages")).Single();
        Assert.Equal(cleared.Poll, listed.Poll, PollComparer);
    }

    [Fact]
    public async Task Single_choice_polls_reject_several_answers_but_multi_choice_accepts_them()
    {
        var (admin, ann, _, group) = await GroupAsync();
        var single = await ReadAsync<MessageDto>(await CreatePollAsync(admin, group.Id, "Day?", ["Mon", "Tue", "Wed"]));
        var multi = await ReadAsync<MessageDto>(await CreatePollAsync(admin, group.Id, "Days?", ["Mon", "Tue", "Wed"], allowMultiple: true));

        await ReadProblemAsync(await VoteAsync(ann, single.Id, single.Poll!.Options[0].Id, single.Poll.Options[1].Id), HttpStatusCode.BadRequest);
        var voted = await ReadAsync<MessageDto>(await VoteAsync(ann, multi.Id, multi.Poll!.Options[0].Id, multi.Poll.Options[2].Id));

        Assert.True(voted.Poll!.AllowMultiple);
        Assert.Equal([1, 0, 1], voted.Poll.Options.Select(o => o.Voters.Count));
        await ReadProblemAsync(await VoteAsync(ann, multi.Id, single.Poll.Options[0].Id), HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Polls_are_validated()
    {
        var (admin, ann, _, group) = await GroupAsync();
        var direct = await StartChatAsync(admin, ann);

        await ReadProblemAsync(await CreatePollAsync(admin, direct.Id, "Q?", ["a", "b"]), HttpStatusCode.BadRequest);
        await ReadProblemAsync(await CreatePollAsync(admin, group.Id, "Q?", ["only one"]), HttpStatusCode.BadRequest);
        await ReadProblemAsync(await CreatePollAsync(admin, group.Id, "Q?", ["same", "SAME"]), HttpStatusCode.BadRequest);
        await ReadProblemAsync(await CreatePollAsync(admin, group.Id, "Q?", ["a", "  "]), HttpStatusCode.BadRequest);
        await ReadProblemAsync(await CreatePollAsync(admin, group.Id, "Q?", Enumerable.Range(1, 11).Select(i => $"o{i}").ToArray()), HttpStatusCode.BadRequest);

        var text = await SendAsync(admin, group.Id, "not a poll");
        await ReadProblemAsync(await VoteAsync(ann, text.Id, Guid.NewGuid()), HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Polls_cannot_be_edited_or_forwarded()
    {
        var (admin, ann, _, group) = await GroupAsync();
        var poll = await ReadAsync<MessageDto>(await CreatePollAsync(admin, group.Id, "Q?", ["a", "b"]));
        var direct = await StartChatAsync(admin, ann);

        await ReadProblemAsync(await admin.Client.PutAsJsonAsync($"/api/messages/{poll.Id}", new { text = "changed" }), HttpStatusCode.BadRequest);
        await ReadProblemAsync(await admin.Client.PostAsJsonAsync($"/api/messages/{poll.Id}/forward", new { conversationId = direct.Id }), HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Votes_are_pushed_to_other_members()
    {
        var (admin, ann, _, group) = await GroupAsync();
        var poll = await ReadAsync<MessageDto>(await CreatePollAsync(admin, group.Id, "Q?", ["a", "b"]));
        await using var hub = await ConnectToHubAsync(admin);
        var updated = new TaskCompletionSource<MessageDto>();
        hub.On<MessageDto>("MessageUpdated", m => updated.TrySetResult(m));

        await VoteAsync(ann, poll.Id, poll.Poll!.Options[1].Id);

        var pushed = await updated.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(ann.Id, pushed.Poll!.Options[1].Voters.Single().UserId);
    }

    private static readonly IEqualityComparer<PollDto?> PollComparer = EqualityComparer<PollDto?>.Create(
        (a, b) => a is not null && b is not null && a.AllowMultiple == b.AllowMultiple
                  && a.Options.Select(o => (o.Id, o.Text, string.Join(",", o.Voters.Select(v => v.UserId))))
                      .SequenceEqual(b.Options.Select(o => (o.Id, o.Text, string.Join(",", o.Voters.Select(v => v.UserId))))));
}
