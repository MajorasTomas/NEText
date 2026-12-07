using System.Net;
using System.Net.Http.Json;
using NEText.Api.Dtos;
using NEText.Api.Tests.Infrastructure;

namespace NEText.Api.Tests;

public class MessageTests(ApiFactory factory) : ApiTestBase(factory)
{
    private async Task<(TestUser Author, TestUser Other, Guid ChatId, MessageDto Message)> ChatWithMessageAsync()
    {
        var author = await CreateUserAsync("author");
        var other = await CreateUserAsync("other");
        await MakeFriendsAsync(author, other);
        var chat = await StartChatAsync(author, other);
        return (author, other, chat.Id, await SendAsync(author, chat.Id, "original text"));
    }

    [Fact]
    public async Task Author_can_edit_a_message_and_it_is_marked_as_edited()
    {
        var (author, other, chatId, message) = await ChatWithMessageAsync();

        var edited = await ReadAsync<MessageDto>(
            await author.Client.PutAsJsonAsync($"/api/messages/{message.Id}", new { text = "edited text" }));

        Assert.Equal("edited text", edited.Text);
        Assert.NotNull(edited.EditedAtUtc);
        var seenByOther = await GetAsync<List<MessageDto>>(other, $"/api/conversations/{chatId}/messages");
        Assert.Equal("edited text", seenByOther.Single().Text);
    }

    [Fact]
    public async Task Editing_someone_elses_message_returns_403()
    {
        var (_, other, _, message) = await ChatWithMessageAsync();

        var response = await other.Client.PutAsJsonAsync($"/api/messages/{message.Id}", new { text = "hacked" });

        await ReadProblemAsync(response, HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Deleting_someone_elses_message_returns_403()
    {
        var (_, other, _, message) = await ChatWithMessageAsync();

        await ReadProblemAsync(await other.Client.DeleteAsync($"/api/messages/{message.Id}"), HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Deleted_message_stays_as_a_placeholder_without_its_text()
    {
        var (author, other, chatId, message) = await ChatWithMessageAsync();

        await EnsureStatusAsync(await author.Client.DeleteAsync($"/api/messages/{message.Id}"), HttpStatusCode.NoContent);

        var placeholder = (await GetAsync<List<MessageDto>>(other, $"/api/conversations/{chatId}/messages")).Single();
        Assert.True(placeholder.IsDeleted);
        Assert.Null(placeholder.Text);
        Assert.Empty(await GetAsync<List<MessageDto>>(other, $"/api/conversations/{chatId}/messages?includeDeleted=false"));
    }

    [Fact]
    public async Task Soft_delete_keeps_the_row_in_the_database()
    {
        var (author, _, _, message) = await ChatWithMessageAsync();

        await author.Client.DeleteAsync($"/api/messages/{message.Id}");

        var row = Factory.WithDatabase(db => db.Messages.Single(m => m.Id == message.Id));
        Assert.NotNull(row.DeletedAtUtc);
    }

    [Fact]
    public async Task Editing_a_deleted_message_returns_409()
    {
        var (author, _, _, message) = await ChatWithMessageAsync();
        await author.Client.DeleteAsync($"/api/messages/{message.Id}");

        var response = await author.Client.PutAsJsonAsync($"/api/messages/{message.Id}", new { text = "back again" });

        await ReadProblemAsync(response, HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Editing_an_unknown_message_returns_404()
    {
        var author = await CreateUserAsync();

        var response = await author.Client.PutAsJsonAsync($"/api/messages/{Guid.NewGuid()}", new { text = "nope" });

        await ReadProblemAsync(response, HttpStatusCode.NotFound);
    }
}
