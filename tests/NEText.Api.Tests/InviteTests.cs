using System.Net;
using NEText.Api.Dtos;
using NEText.Api.Tests.Infrastructure;

namespace NEText.Api.Tests;

public class InviteTests(ApiFactory factory) : ApiTestBase(factory)
{
    private async Task<(TestUser Admin, TestUser Member, ConversationDto Group)> GroupAsync()
    {
        var admin = await CreateUserAsync("admin");
        var member = await CreateUserAsync("member");
        await MakeFriendsAsync(admin, member);
        return (admin, member, await CreateGroupAsync(admin, "book club", member));
    }

    [Fact]
    public async Task Anyone_with_the_link_can_join()
    {
        var (admin, member, group) = await GroupAsync();
        var newcomer = await CreateUserAsync("newcomer");
        var invite = await ReadAsync<GroupInviteDto>(await admin.Client.PostAsync($"/api/groups/{group.Id}/invite", null));
        Assert.True(invite.Code.Length >= 16);

        var preview = await GetAsync<InvitePreviewDto>(newcomer, $"/api/invites/{invite.Code}");
        Assert.Equal(group.Id, preview.GroupId);
        Assert.Equal("book club", preview.Name);
        Assert.Equal(2, preview.MemberCount);
        Assert.False(preview.IsMember);

        var join = await newcomer.Client.PostAsync($"/api/invites/{invite.Code}/join", null);
        await EnsureStatusAsync(join, HttpStatusCode.Created);
        Assert.Equal(3, (await ReadAsync<ConversationDto>(join)).MemberCount);

        var members = await GetAsync<List<GroupMemberDto>>(member, $"/api/groups/{group.Id}/members");
        Assert.Contains(members, m => m.User.Id == newcomer.Id && m.Role == Entities.ParticipantRole.Member);
        Assert.True((await GetAsync<InvitePreviewDto>(newcomer, $"/api/invites/{invite.Code}")).IsMember);

        await EnsureStatusAsync(await newcomer.Client.PostAsync($"/api/invites/{invite.Code}/join", null), HttpStatusCode.OK);
    }

    [Fact]
    public async Task Resetting_or_turning_off_the_link_stops_the_old_one()
    {
        var (admin, _, group) = await GroupAsync();
        var newcomer = await CreateUserAsync("newcomer");
        var first = await ReadAsync<GroupInviteDto>(await admin.Client.PostAsync($"/api/groups/{group.Id}/invite", null));

        var second = await ReadAsync<GroupInviteDto>(await admin.Client.PostAsync($"/api/groups/{group.Id}/invite", null));
        Assert.NotEqual(first.Code, second.Code);
        Assert.Equal(second.Code, (await GetAsync<GroupInviteDto>(admin, $"/api/groups/{group.Id}/invite")).Code);
        await ReadProblemAsync(await newcomer.Client.PostAsync($"/api/invites/{first.Code}/join", null), HttpStatusCode.NotFound);

        await EnsureStatusAsync(await admin.Client.DeleteAsync($"/api/groups/{group.Id}/invite"), HttpStatusCode.NoContent);
        await ReadProblemAsync(await newcomer.Client.GetAsync($"/api/invites/{second.Code}"), HttpStatusCode.NotFound);
        await ReadProblemAsync(await admin.Client.GetAsync($"/api/groups/{group.Id}/invite"), HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Only_admins_manage_the_link()
    {
        var (admin, member, group) = await GroupAsync();
        await admin.Client.PostAsync($"/api/groups/{group.Id}/invite", null);

        await ReadProblemAsync(await member.Client.GetAsync($"/api/groups/{group.Id}/invite"), HttpStatusCode.Forbidden);
        await ReadProblemAsync(await member.Client.PostAsync($"/api/groups/{group.Id}/invite", null), HttpStatusCode.Forbidden);
        await ReadProblemAsync(await member.Client.DeleteAsync($"/api/groups/{group.Id}/invite"), HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Unknown_codes_and_anonymous_callers_are_refused()
    {
        var user = await CreateUserAsync("user");

        await ReadProblemAsync(await user.Client.GetAsync("/api/invites/not-a-real-code"), HttpStatusCode.NotFound);
        await ReadProblemAsync(await user.Client.PostAsync("/api/invites/not-a-real-code/join", null), HttpStatusCode.NotFound);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Anonymous().GetAsync("/api/invites/whatever")).StatusCode);
    }
}
