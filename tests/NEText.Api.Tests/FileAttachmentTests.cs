using System.Net;
using System.Net.Http.Headers;
using System.Text;
using NEText.Api.Dtos;
using NEText.Api.Tests.Infrastructure;

namespace NEText.Api.Tests;

public class FileAttachmentTests(ApiFactory factory) : ApiTestBase(factory)
{
    private async Task<(TestUser Me, TestUser Friend, ConversationDto Chat)> ChatAsync()
    {
        var me = await CreateUserAsync("me");
        var friend = await CreateUserAsync("friend");
        await MakeFriendsAsync(me, friend);
        return (me, friend, await StartChatAsync(me, friend));
    }

    private static Task<HttpResponseMessage> SendFilesAsync(TestUser user, Guid conversationId, string? text,
        params (string FileName, byte[] Bytes)[] files)
    {
        var form = new MultipartFormDataContent();
        if (text is not null)
        {
            form.Add(new StringContent(text), "text");
        }
        foreach (var (fileName, bytes) in files)
        {
            var file = new ByteArrayContent(bytes);
            file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            form.Add(file, "files", fileName);
        }
        return user.Client.PostAsync($"/api/conversations/{conversationId}/messages/files", form);
    }

    private static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.4\n% test document\n%%EOF");

    [Fact]
    public async Task A_sent_file_downloads_as_an_attachment()
    {
        var (me, friend, chat) = await ChatAsync();

        var message = await ReadAsync<MessageDto>(await SendFilesAsync(me, chat.Id, "the report", ("Q3 report.pdf", Pdf)));

        Assert.Equal("the report", message.Text);
        var file = Assert.Single(message.Attachments);
        Assert.Equal("Q3 report.pdf", file.FileName);
        Assert.Equal("application/pdf", file.ContentType);
        Assert.Equal(Pdf.Length, file.SizeBytes);

        var download = await Anonymous().GetAsync(file.Url);
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal("attachment", download.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal("nosniff", download.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal(Pdf, await download.Content.ReadAsByteArrayAsync());

        var seenByFriend = (await GetAsync<List<MessageDto>>(friend, $"/api/conversations/{chat.Id}/messages")).Single();
        Assert.Equal(file.Id, seenByFriend.Attachments.Single().Id);
    }

    [Fact]
    public async Task Files_without_text_are_allowed_and_types_are_detected_by_extension()
    {
        var (me, _, chat) = await ChatAsync();

        var message = await ReadAsync<MessageDto>(await SendFilesAsync(me, chat.Id, null,
            ("notes.txt", "hello"u8.ToArray()), ("data.ZIP", [0x50, 0x4B, 0x03, 0x04])));

        Assert.Equal("", message.Text);
        Assert.Equal(["text/plain", "application/zip"], message.Attachments.Select(a => a.ContentType));
        Assert.Equal("data.zip", message.Attachments[1].FileName);
    }

    [Fact]
    public async Task Unsupported_types_and_too_many_files_are_rejected()
    {
        var (me, _, chat) = await ChatAsync();

        var exe = await ReadProblemAsync(await SendFilesAsync(me, chat.Id, null, ("setup.exe", [0x4D, 0x5A])), HttpStatusCode.BadRequest);
        Assert.Contains("can't be sent", exe.Detail);

        var tooMany = Enumerable.Range(1, 6).Select(i => ($"f{i}.txt", "x"u8.ToArray())).ToArray();
        await ReadProblemAsync(await SendFilesAsync(me, chat.Id, null, tooMany), HttpStatusCode.BadRequest);

        await ReadProblemAsync(await SendFilesAsync(me, chat.Id, null, ("empty.pdf", [])), HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Deleting_the_message_deletes_the_file()
    {
        var (me, _, chat) = await ChatAsync();
        var message = await ReadAsync<MessageDto>(await SendFilesAsync(me, chat.Id, null, ("a.pdf", Pdf)));
        var url = message.Attachments.Single().Url;

        await me.Client.DeleteAsync($"/api/messages/{message.Id}");

        Assert.Equal(HttpStatusCode.NotFound, (await Anonymous().GetAsync(url)).StatusCode);
        Assert.False(File.Exists(Path.Combine(Factory.StoragePath, $"{message.Attachments.Single().Id:N}.pdf")));
    }
}
