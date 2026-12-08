using System.Net;
using System.Net.Http.Headers;
using NEText.Api.Dtos;
using NEText.Api.Tests.Infrastructure;

namespace NEText.Api.Tests;

public class GroupAvatarTests(ApiFactory factory) : ApiTestBase(factory)
{
    private static Task<HttpResponseMessage> UploadAsync(TestUser user, Guid groupId, byte[] bytes)
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(file, "image", "group.png");
        return user.Client.PutAsync($"/api/groups/{groupId}/avatar", form);
    }

    private async Task<(TestUser Admin, TestUser Member, ConversationDto Group)> GroupAsync()
    {
        var admin = await CreateUserAsync("admin");
        var member = await CreateUserAsync("member");
        await MakeFriendsAsync(admin, member);
        return (admin, member, await CreateGroupAsync(admin, "photo club", member));
    }

    [Fact]
    public async Task Admin_sets_a_group_picture_that_members_see()
    {
        var (admin, member, group) = await GroupAsync();
        Assert.Null(group.AvatarUrl);

        var updated = await ReadAsync<ConversationDto>(await UploadAsync(admin, group.Id, TestImages.Create(300, 200)));

        Assert.NotNull(updated.AvatarUrl);
        var seen = (await GetAsync<List<ConversationDto>>(member, "/api/conversations")).Single(c => c.Id == group.Id);
        Assert.Equal(updated.AvatarUrl, seen.AvatarUrl);
        var download = await Anonymous().GetAsync(updated.AvatarUrl);
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal((256, 256), TestImages.SizeOf(await download.Content.ReadAsByteArrayAsync()));
    }

    [Fact]
    public async Task Members_who_are_not_admins_cannot_change_it()
    {
        var (_, member, group) = await GroupAsync();

        await ReadProblemAsync(await UploadAsync(member, group.Id, TestImages.Create(50, 50)), HttpStatusCode.Forbidden);
        await ReadProblemAsync(await member.Client.DeleteAsync($"/api/groups/{group.Id}/avatar"), HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Replacing_or_removing_the_picture_deletes_the_old_file()
    {
        var (admin, _, group) = await GroupAsync();
        var first = (await ReadAsync<ConversationDto>(await UploadAsync(admin, group.Id, TestImages.Create(50, 50)))).AvatarUrl!;

        var second = (await ReadAsync<ConversationDto>(await UploadAsync(admin, group.Id, TestImages.Create(60, 60)))).AvatarUrl!;
        Assert.NotEqual(first, second);
        Assert.Equal(HttpStatusCode.NotFound, (await Anonymous().GetAsync(first)).StatusCode);

        var removed = await ReadAsync<ConversationDto>(await admin.Client.DeleteAsync($"/api/groups/{group.Id}/avatar"));
        Assert.Null(removed.AvatarUrl);
        Assert.Equal(HttpStatusCode.NotFound, (await Anonymous().GetAsync(second)).StatusCode);
    }

    [Fact]
    public async Task Deleting_the_group_deletes_its_picture()
    {
        var (admin, _, group) = await GroupAsync();
        var url = (await ReadAsync<ConversationDto>(await UploadAsync(admin, group.Id, TestImages.Create(50, 50)))).AvatarUrl!;

        await admin.Client.DeleteAsync($"/api/groups/{group.Id}");

        Assert.Equal(HttpStatusCode.NotFound, (await Anonymous().GetAsync(url)).StatusCode);
        Assert.False(File.Exists(Path.Combine(Factory.StoragePath, $"avatar_{Guid.Parse(url.Split('/')[^1]):N}.jpg")));
    }

    [Fact]
    public async Task Direct_chats_have_no_group_picture()
    {
        var me = await CreateUserAsync("me");
        var friend = await CreateUserAsync("friend");
        await MakeFriendsAsync(me, friend);
        var chat = await StartChatAsync(me, friend);

        await ReadProblemAsync(await UploadAsync(me, chat.Id, TestImages.Create(50, 50)), HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Non_images_are_rejected()
    {
        var (admin, _, group) = await GroupAsync();

        await ReadProblemAsync(await UploadAsync(admin, group.Id, "not an image"u8.ToArray()), HttpStatusCode.BadRequest);
    }
}
