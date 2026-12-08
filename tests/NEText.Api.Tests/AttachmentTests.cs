using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NEText.Api.Auth;
using NEText.Api.Dtos;
using NEText.Api.Storage;
using NEText.Api.Tests.Infrastructure;
using SkiaSharp;

namespace NEText.Api.Tests;

public class AttachmentTests(ApiFactory factory) : ApiTestBase(factory)
{
    private async Task<(TestUser Me, TestUser Friend, ConversationDto Chat)> ChatAsync()
    {
        var me = await CreateUserAsync("me");
        var friend = await CreateUserAsync("friend");
        await MakeFriendsAsync(me, friend);
        return (me, friend, await StartChatAsync(me, friend));
    }

    private static Task<HttpResponseMessage> SendImagesAsync(TestUser user, Guid conversationId, string? text,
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
            form.Add(file, "images", fileName);
        }
        return user.Client.PostAsync($"/api/conversations/{conversationId}/messages/images", form);
    }

    private Task<HttpResponseMessage> DownloadAsync(string url) => Anonymous().GetAsync(url);

    private int StoredFileCount() =>
        Directory.Exists(Factory.StoragePath) ? Directory.GetFiles(Factory.StoragePath).Length : 0;

    [Fact]
    public async Task Sent_images_come_back_on_the_message_and_can_be_downloaded()
    {
        var (me, friend, chat) = await ChatAsync();

        var message = await ReadAsync<MessageDto>(
            await SendImagesAsync(me, chat.Id, "look at this", ("holiday.png", TestImages.Create(640, 480))));

        Assert.Equal("look at this", message.Text);
        var image = Assert.Single(message.Attachments);
        Assert.Equal("holiday.png", image.FileName);
        Assert.Equal("image/png", image.ContentType);
        Assert.Equal((640, 480), (image.Width, image.Height));

        var seenByFriend = (await GetAsync<List<MessageDto>>(friend, $"/api/conversations/{chat.Id}/messages")).Single();
        var download = await DownloadAsync(seenByFriend.Attachments.Single().Url);
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal("image/png", download.Content.Headers.ContentType?.MediaType);
        Assert.Equal((640, 480), TestImages.SizeOf(await download.Content.ReadAsByteArrayAsync()));
    }

    [Fact]
    public async Task An_image_message_does_not_need_text_and_shows_in_the_chat_list()
    {
        var (me, friend, chat) = await ChatAsync();

        var message = await ReadAsync<MessageDto>(await SendImagesAsync(me, chat.Id, null, ("a.png", TestImages.Create(10, 10))));

        Assert.Equal("", message.Text);
        var preview = (await GetAsync<List<ConversationDto>>(friend, "/api/conversations")).Single(c => c.Id == chat.Id);
        Assert.Single(preview.LastMessage!.Attachments);
    }

    [Fact]
    public async Task Several_images_can_be_sent_in_one_message()
    {
        var (me, _, chat) = await ChatAsync();

        var message = await ReadAsync<MessageDto>(await SendImagesAsync(me, chat.Id, null,
            ("1.png", TestImages.Create(20, 20)),
            ("2.jpg", TestImages.Create(20, 20, SKEncodedImageFormat.Jpeg)),
            ("3.webp", TestImages.Create(20, 20, SKEncodedImageFormat.Webp))));

        Assert.Equal(["image/png", "image/jpeg", "image/webp"], message.Attachments.Select(a => a.ContentType));
    }

    [Fact]
    public async Task Large_images_are_scaled_down_and_get_a_small_thumbnail()
    {
        var (me, _, chat) = await ChatAsync();

        var image = (await ReadAsync<MessageDto>(await SendImagesAsync(me, chat.Id, null, ("big.png", TestImages.Create(3000, 1500)))))
            .Attachments.Single();

        Assert.Equal((2048, 1024), (image.Width, image.Height));
        var thumbnail = await (await DownloadAsync(image.ThumbnailUrl)).Content.ReadAsByteArrayAsync();
        Assert.Equal((480, 240), TestImages.SizeOf(thumbnail));
    }

    [Fact]
    public async Task Photo_metadata_is_removed_and_the_rotation_is_applied()
    {
        var (me, _, chat) = await ChatAsync();
        var photo = TestImages.JpegWithExif(300, 100, orientation: 6, description: "SECRET-GPS-54.68N-25.28E");
        Assert.Contains("SECRET-GPS", Encoding.ASCII.GetString(photo));

        var image = (await ReadAsync<MessageDto>(await SendImagesAsync(me, chat.Id, null, ("phone.jpg", photo)))).Attachments.Single();

        var stored = await (await DownloadAsync(image.Url)).Content.ReadAsByteArrayAsync();
        Assert.DoesNotContain("SECRET-GPS", Encoding.ASCII.GetString(stored));
        Assert.DoesNotContain("Exif", Encoding.ASCII.GetString(stored));
        Assert.Equal((100, 300), (image.Width, image.Height));
        Assert.Equal((100, 300), TestImages.SizeOf(stored));
    }

    [Fact]
    public async Task Files_that_are_not_images_are_rejected_even_with_an_image_name()
    {
        var (me, _, chat) = await ChatAsync();

        var response = await SendImagesAsync(me, chat.Id, null, ("totally-a-photo.png", Encoding.UTF8.GetBytes("<script>alert(1)</script>")));

        var problem = await ReadProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.Contains("JPEG, PNG, GIF and WebP", problem.Detail);
    }

    [Fact]
    public async Task At_most_five_images_per_message()
    {
        var (me, _, chat) = await ChatAsync();
        var files = Enumerable.Range(1, 6).Select(i => ($"{i}.png", TestImages.Create(5, 5))).ToArray();

        await ReadProblemAsync(await SendImagesAsync(me, chat.Id, null, files), HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Images_over_10_MB_are_rejected()
    {
        var (me, _, chat) = await ChatAsync();

        var response = await SendImagesAsync(me, chat.Id, null, ("huge.jpg", new byte[10 * 1024 * 1024 + 1]));

        var problem = await ReadProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.Contains("larger than 10 MB", problem.Detail);
    }

    [Fact]
    public async Task Sending_without_any_image_returns_400()
    {
        var (me, _, chat) = await ChatAsync();

        await ReadProblemAsync(await SendImagesAsync(me, chat.Id, "only text"), HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Outsiders_cannot_post_images_into_a_conversation()
    {
        var (_, _, chat) = await ChatAsync();
        var outsider = await CreateUserAsync("outsider");

        var response = await SendImagesAsync(outsider, chat.Id, null, ("a.png", TestImages.Create(5, 5)));

        await ReadProblemAsync(response, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_tampered_or_expired_link_is_refused()
    {
        var (me, _, chat) = await ChatAsync();
        var image = (await ReadAsync<MessageDto>(await SendImagesAsync(me, chat.Id, null, ("a.png", TestImages.Create(5, 5))))).Attachments.Single();

        var otherImage = image.Url.Replace(image.Id.ToString(), Guid.NewGuid().ToString());
        var noSignature = image.Url[..image.Url.IndexOf("&sig=", StringComparison.Ordinal)];
        var oldSigner = new AttachmentUrlSigner(
            Factory.Services.GetRequiredService<IOptions<JwtOptions>>(),
            new FixedTime(DateTimeOffset.UtcNow.AddHours(-3)));
        var expired = oldSigner.CreateUrl(image.Id, AttachmentUrlSigner.Full);

        await ReadProblemAsync(await DownloadAsync(otherImage), HttpStatusCode.Forbidden);
        await ReadProblemAsync(await DownloadAsync(noSignature), HttpStatusCode.Forbidden);
        await ReadProblemAsync(await DownloadAsync(expired), HttpStatusCode.Forbidden);
        Assert.Equal(HttpStatusCode.OK, (await DownloadAsync(image.Url)).StatusCode);
    }

    [Fact]
    public async Task Deleting_the_message_deletes_the_images()
    {
        var (me, friend, chat) = await ChatAsync();
        var message = await ReadAsync<MessageDto>(await SendImagesAsync(me, chat.Id, null, ("a.png", TestImages.Create(800, 600))));
        var image = message.Attachments.Single();
        var filesBefore = StoredFileCount();

        await EnsureStatusAsync(await me.Client.DeleteAsync($"/api/messages/{message.Id}"), HttpStatusCode.NoContent);

        await ReadProblemAsync(await DownloadAsync(image.Url), HttpStatusCode.NotFound);
        Assert.Empty((await GetAsync<List<MessageDto>>(friend, $"/api/conversations/{chat.Id}/messages")).Single().Attachments);
        Assert.Equal(filesBefore - 2, StoredFileCount());
    }

    [Fact]
    public async Task Deleting_a_group_deletes_its_images()
    {
        var admin = await CreateUserAsync("admin");
        var member = await CreateUserAsync("member");
        await MakeFriendsAsync(admin, member);
        var group = await CreateGroupAsync(admin, "photo group", member);
        var image = (await ReadAsync<MessageDto>(await SendImagesAsync(member, group.Id, null, ("a.png", TestImages.Create(800, 600)))))
            .Attachments.Single();
        Assert.True(File.Exists(Path.Combine(Factory.StoragePath, $"{image.Id:N}.png")));

        await EnsureStatusAsync(await admin.Client.DeleteAsync($"/api/groups/{group.Id}"), HttpStatusCode.NoContent);

        Assert.False(File.Exists(Path.Combine(Factory.StoragePath, $"{image.Id:N}.png")));
        Assert.False(File.Exists(Path.Combine(Factory.StoragePath, $"{image.Id:N}_thumb.png")));
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
