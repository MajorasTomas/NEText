using System.Net;
using System.Net.Http.Headers;
using NEText.Api.Dtos;
using NEText.Api.Tests.Infrastructure;

namespace NEText.Api.Tests;

public class VoiceMessageTests(ApiFactory factory) : ApiTestBase(factory)
{
    private static readonly byte[] WebmHeader = [0x1A, 0x45, 0xDF, 0xA3];

    private static byte[] FakeRecording(byte[] header, int size = 2000)
    {
        var bytes = new byte[size];
        Random.Shared.NextBytes(bytes);
        header.CopyTo(bytes, 0);
        return bytes;
    }

    private async Task<(TestUser Me, TestUser Friend, ConversationDto Chat)> ChatAsync()
    {
        var me = await CreateUserAsync("me");
        var friend = await CreateUserAsync("friend");
        await MakeFriendsAsync(me, friend);
        return (me, friend, await StartChatAsync(me, friend));
    }

    private static Task<HttpResponseMessage> SendVoiceAsync(TestUser user, Guid conversationId, byte[]? audio, int? durationMs = 4200)
    {
        var form = new MultipartFormDataContent();
        if (audio is not null)
        {
            var file = new ByteArrayContent(audio);
            file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            form.Add(file, "audio", "recording.webm");
        }
        if (durationMs is not null)
        {
            form.Add(new StringContent(durationMs.ToString()!), "durationMs");
        }
        return user.Client.PostAsync($"/api/conversations/{conversationId}/messages/voice", form);
    }

    private int StoredFileCount() =>
        Directory.Exists(Factory.StoragePath) ? Directory.GetFiles(Factory.StoragePath).Length : 0;

    [Fact]
    public async Task A_voice_message_can_be_sent_and_played_by_the_friend()
    {
        var (me, friend, chat) = await ChatAsync();
        var recording = FakeRecording(WebmHeader);

        var message = await ReadAsync<MessageDto>(await SendVoiceAsync(me, chat.Id, recording));

        Assert.Equal("", message.Text);
        var voice = Assert.Single(message.Attachments);
        Assert.Equal("audio/webm", voice.ContentType);
        Assert.Equal(4200, voice.DurationMs);
        Assert.Equal(recording.Length, voice.SizeBytes);

        var seen = (await GetAsync<List<MessageDto>>(friend, $"/api/conversations/{chat.Id}/messages")).Single();
        var download = await Anonymous().GetAsync(seen.Attachments.Single().Url);
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal("audio/webm", download.Content.Headers.ContentType?.MediaType);
        Assert.Equal(recording, await download.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task Players_can_ask_for_part_of_the_file()
    {
        var (me, _, chat) = await ChatAsync();
        var recording = FakeRecording(WebmHeader);
        var url = (await ReadAsync<MessageDto>(await SendVoiceAsync(me, chat.Id, recording))).Attachments.Single().Url;

        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Range = new RangeHeaderValue(100, 199);
        var partial = await Anonymous().SendAsync(request);

        Assert.Equal(HttpStatusCode.PartialContent, partial.StatusCode);
        Assert.Equal(recording[100..200], await partial.Content.ReadAsByteArrayAsync());
    }

    [Theory]
    [InlineData(new byte[] { (byte)'O', (byte)'g', (byte)'g', (byte)'S' }, "audio/ogg")]
    [InlineData(new byte[] { 0, 0, 0, 0x20, (byte)'f', (byte)'t', (byte)'y', (byte)'p' }, "audio/mp4")]
    [InlineData(new byte[] { (byte)'I', (byte)'D', (byte)'3' }, "audio/mpeg")]
    public async Task Common_recording_formats_are_recognised(byte[] header, string contentType)
    {
        var (me, _, chat) = await ChatAsync();

        var message = await ReadAsync<MessageDto>(await SendVoiceAsync(me, chat.Id, FakeRecording(header)));

        Assert.Equal(contentType, message.Attachments.Single().ContentType);
    }

    [Fact]
    public async Task Duration_is_optional()
    {
        var (me, _, chat) = await ChatAsync();

        var message = await ReadAsync<MessageDto>(await SendVoiceAsync(me, chat.Id, FakeRecording(WebmHeader), durationMs: null));

        Assert.Null(message.Attachments.Single().DurationMs);
    }

    [Fact]
    public async Task A_file_that_is_not_audio_is_rejected()
    {
        var (me, _, chat) = await ChatAsync();

        var problem = await ReadProblemAsync(await SendVoiceAsync(me, chat.Id, TestImages.Create(10, 10)), HttpStatusCode.BadRequest);

        Assert.Contains("WebM", problem.Detail);
    }

    [Fact]
    public async Task Recordings_longer_than_five_minutes_are_rejected()
    {
        var (me, _, chat) = await ChatAsync();

        await ReadProblemAsync(await SendVoiceAsync(me, chat.Id, FakeRecording(WebmHeader), durationMs: 5 * 60 * 1000 + 1), HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Recordings_larger_than_five_megabytes_are_rejected()
    {
        var (me, _, chat) = await ChatAsync();

        var problem = await ReadProblemAsync(
            await SendVoiceAsync(me, chat.Id, FakeRecording(WebmHeader, 5 * 1024 * 1024 + 1)), HttpStatusCode.BadRequest);

        Assert.Contains("5 MB", problem.Detail);
    }

    [Fact]
    public async Task Sending_without_a_recording_returns_400()
    {
        var (me, _, chat) = await ChatAsync();

        await ReadProblemAsync(await SendVoiceAsync(me, chat.Id, null), HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Outsiders_cannot_send_voice_messages()
    {
        var (_, _, chat) = await ChatAsync();
        var outsider = await CreateUserAsync("outsider");

        Assert.Equal(HttpStatusCode.NotFound, (await SendVoiceAsync(outsider, chat.Id, FakeRecording(WebmHeader))).StatusCode);
    }

    [Fact]
    public async Task Deleting_a_voice_message_deletes_the_file()
    {
        var (me, _, chat) = await ChatAsync();
        var message = await ReadAsync<MessageDto>(await SendVoiceAsync(me, chat.Id, FakeRecording(WebmHeader)));
        var filesBefore = StoredFileCount();

        await EnsureStatusAsync(await me.Client.DeleteAsync($"/api/messages/{message.Id}"), HttpStatusCode.NoContent);

        Assert.Equal(filesBefore - 1, StoredFileCount());
        Assert.Equal(HttpStatusCode.NotFound, (await Anonymous().GetAsync(message.Attachments.Single().Url)).StatusCode);
    }
}
