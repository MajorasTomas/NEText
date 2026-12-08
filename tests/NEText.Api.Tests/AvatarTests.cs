using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using NEText.Api.Dtos;
using NEText.Api.Tests.Infrastructure;

namespace NEText.Api.Tests;

public class AvatarTests(ApiFactory factory) : ApiTestBase(factory)
{
    private static Task<HttpResponseMessage> UploadAsync(TestUser user, byte[] bytes, string fileName = "me.png")
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(file, "image", fileName);
        return user.Client.PutAsync("/api/account/avatar", form);
    }

    private bool IsStored(string avatarUrl) =>
        File.Exists(Path.Combine(Factory.StoragePath, $"avatar_{Guid.Parse(avatarUrl.Split('/')[^1]):N}.jpg"));

    [Fact]
    public async Task Uploaded_picture_is_a_square_jpeg_anyone_can_download()
    {
        var me = await CreateUserAsync();

        var updated = await ReadAsync<CurrentUserDto>(await UploadAsync(me, TestImages.Create(800, 500)));

        Assert.NotNull(updated.AvatarUrl);
        Assert.Equal(updated.AvatarUrl, (await GetAsync<CurrentUserDto>(me, "/api/auth/me")).AvatarUrl);
        var download = await Anonymous().GetAsync(updated.AvatarUrl);
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal("image/jpeg", download.Content.Headers.ContentType?.MediaType);
        Assert.Equal((256, 256), TestImages.SizeOf(await download.Content.ReadAsByteArrayAsync()));
    }

    [Fact]
    public async Task Other_users_see_the_picture_in_chats_messages_search_requests_and_groups()
    {
        var me = await CreateUserAsync("me");
        var friend = await CreateUserAsync("friend");
        var stranger = await CreateUserAsync("stranger");
        await MakeFriendsAsync(me, friend);
        var chat = await StartChatAsync(me, friend);
        await SendAsync(me, chat.Id, "hi");
        var group = await CreateGroupAsync(friend, "group", me);
        await stranger.Client.PostAsJsonAsync("/api/friend-requests", new { toUserId = me.Id });

        var url = (await ReadAsync<CurrentUserDto>(await UploadAsync(me, TestImages.Create(64, 64)))).AvatarUrl;

        var chats = await GetAsync<List<ConversationDto>>(friend, "/api/conversations");
        Assert.Equal(url, chats.Single(c => c.OtherUser?.Id == me.Id).OtherUser!.AvatarUrl);
        var found = await GetAsync<List<UserDto>>(friend, $"/api/users/search?q={me.Username}");
        Assert.Equal(url, found.Single(u => u.Id == me.Id).AvatarUrl);
        var members = await GetAsync<List<GroupMemberDto>>(friend, $"/api/groups/{group.Id}/members");
        Assert.Equal(url, members.Single(m => m.User.Id == me.Id).User.AvatarUrl);
        var messages = await GetAsync<List<MessageDto>>(friend, $"/api/conversations/{chat.Id}/messages");
        Assert.Equal(url, messages.Single().SenderAvatarUrl);
        var outgoing = await GetAsync<List<FriendRequestDto>>(stranger, "/api/friend-requests/outgoing");
        Assert.Equal(url, outgoing.Single().To.AvatarUrl);
    }

    [Fact]
    public async Task Users_without_a_picture_have_no_avatar_url()
    {
        var me = await CreateUserAsync();

        Assert.Null((await GetAsync<CurrentUserDto>(me, "/api/auth/me")).AvatarUrl);
    }

    [Fact]
    public async Task Replacing_the_picture_gives_a_new_url_and_removes_the_old_file()
    {
        var me = await CreateUserAsync();
        var first = (await ReadAsync<CurrentUserDto>(await UploadAsync(me, TestImages.Create(50, 50)))).AvatarUrl!;

        var second = (await ReadAsync<CurrentUserDto>(await UploadAsync(me, TestImages.Create(60, 60)))).AvatarUrl!;

        Assert.NotEqual(first, second);
        Assert.Equal(HttpStatusCode.NotFound, (await Anonymous().GetAsync(first)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Anonymous().GetAsync(second)).StatusCode);
        Assert.False(IsStored(first));
        Assert.True(IsStored(second));
    }

    [Fact]
    public async Task Removing_the_picture_clears_the_url_and_deletes_the_file()
    {
        var me = await CreateUserAsync();
        var url = (await ReadAsync<CurrentUserDto>(await UploadAsync(me, TestImages.Create(50, 50)))).AvatarUrl!;

        var updated = await ReadAsync<CurrentUserDto>(await me.Client.DeleteAsync("/api/account/avatar"));

        Assert.Null(updated.AvatarUrl);
        Assert.Equal(HttpStatusCode.NotFound, (await Anonymous().GetAsync(url)).StatusCode);
        Assert.False(IsStored(url));
    }

    [Fact]
    public async Task Deleting_the_account_deletes_the_picture()
    {
        var me = await CreateUserAsync();
        var url = (await ReadAsync<CurrentUserDto>(await UploadAsync(me, TestImages.Create(50, 50)))).AvatarUrl!;

        await EnsureStatusAsync(await me.Client.SendAsync(new HttpRequestMessage(HttpMethod.Delete, "/api/account")
        {
            Content = JsonContent.Create(new { password = me.Password })
        }), HttpStatusCode.NoContent);

        Assert.Equal(HttpStatusCode.NotFound, (await Anonymous().GetAsync(url)).StatusCode);
        Assert.False(IsStored(url));
    }

    [Fact]
    public async Task A_file_that_is_not_an_image_is_rejected()
    {
        var me = await CreateUserAsync();

        var problem = await ReadProblemAsync(await UploadAsync(me, "hello"u8.ToArray(), "notes.txt"), HttpStatusCode.BadRequest);

        Assert.Contains("JPEG", problem.Detail);
        Assert.Null((await GetAsync<CurrentUserDto>(me, "/api/auth/me")).AvatarUrl);
    }

    [Fact]
    public async Task Uploading_without_a_file_returns_400()
    {
        var me = await CreateUserAsync();

        await ReadProblemAsync(await me.Client.PutAsync("/api/account/avatar", new MultipartFormDataContent()), HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Uploading_requires_login()
    {
        var form = new MultipartFormDataContent { { new ByteArrayContent(TestImages.Create(10, 10)), "image", "a.png" } };

        Assert.Equal(HttpStatusCode.Unauthorized, (await Anonymous().PutAsync("/api/account/avatar", form)).StatusCode);
    }

    [Fact]
    public async Task An_unknown_picture_returns_404()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await Anonymous().GetAsync($"/api/avatars/{Guid.NewGuid()}")).StatusCode);
    }
}
