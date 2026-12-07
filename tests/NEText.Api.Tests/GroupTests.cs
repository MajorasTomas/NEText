using System.Net;
using System.Net.Http.Json;
using NEText.Api.Dtos;
using NEText.Api.Entities;
using NEText.Api.Tests.Infrastructure;

namespace NEText.Api.Tests;

public class GroupTests(ApiFactory factory) : ApiTestBase(factory)
{
    private async Task<(TestUser Admin, TestUser Member1, TestUser Member2, ConversationDto Group)> GroupOfThreeAsync()
    {
        var admin = await CreateUserAsync("admin");
        var member1 = await CreateUserAsync("member1");
        var member2 = await CreateUserAsync("member2");
        await MakeFriendsAsync(admin, member1);
        await MakeFriendsAsync(admin, member2);
        return (admin, member1, member2, await CreateGroupAsync(admin, "test group", member1, member2));
    }

    private static Task<List<GroupMemberDto>> MembersAsync(TestUser user, Guid groupId, string query = "") =>
        GetAsync<List<GroupMemberDto>>(user, $"/api/groups/{groupId}/members{query}");

    [Fact]
    public async Task Creator_becomes_admin_and_everyone_else_a_member()
    {
        var (admin, member1, member2, group) = await GroupOfThreeAsync();

        var members = await MembersAsync(member1, group.Id);

        Assert.Equal(ConversationType.Group, group.Type);
        Assert.Equal("test group", group.Name);
        Assert.Equal(3, group.MemberCount);
        Assert.Equal(admin.Id, members[0].User.Id);
        Assert.Equal(ParticipantRole.Admin, members[0].Role);
        Assert.All(members.Skip(1), m => Assert.Equal(ParticipantRole.Member, m.Role));
        Assert.Contains(members, m => m.User.Id == member2.Id);
    }

    [Fact]
    public async Task Members_can_be_filtered_by_role()
    {
        var (admin, member1, _, group) = await GroupOfThreeAsync();

        var admins = await MembersAsync(member1, group.Id, "?role=Admin");
        var regular = await MembersAsync(member1, group.Id, "?role=Member");

        Assert.Equal([admin.Id], admins.Select(m => m.User.Id));
        Assert.Equal(2, regular.Count);
    }

    [Fact]
    public async Task A_group_can_only_include_friends()
    {
        var me = await CreateUserAsync();
        var stranger = await CreateUserAsync("stranger");

        var response = await me.Client.PostAsJsonAsync("/api/groups", new { name = "nope", memberIds = new[] { stranger.Id } });

        await ReadProblemAsync(response, HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task A_group_needs_at_least_one_other_member()
    {
        var me = await CreateUserAsync();

        var response = await me.Client.PostAsJsonAsync("/api/groups", new { name = "alone", memberIds = new[] { me.Id } });

        await ReadProblemAsync(response, HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task All_members_can_chat_in_the_group()
    {
        var (admin, member1, member2, group) = await GroupOfThreeAsync();

        await SendAsync(admin, group.Id, "hello group");
        await SendAsync(member1, group.Id, "hi admin");

        var seenByMember2 = await GetAsync<List<MessageDto>>(member2, $"/api/conversations/{group.Id}/messages");
        Assert.Equal(["hi admin", "hello group"], seenByMember2.Select(m => m.Text));
        Assert.Equal(2, (await GetAsync<ConversationDto>(member2, $"/api/conversations/{group.Id}")).UnreadCount);
    }

    [Fact]
    public async Task Only_admins_can_rename()
    {
        var (admin, member1, _, group) = await GroupOfThreeAsync();

        var asMember = await member1.Client.PatchAsJsonAsync($"/api/groups/{group.Id}", new { name = "member rename" });
        var asAdmin = await admin.Client.PatchAsJsonAsync($"/api/groups/{group.Id}", new { name = "  renamed  " });

        await ReadProblemAsync(asMember, HttpStatusCode.Forbidden);
        Assert.Equal("renamed", (await ReadAsync<ConversationDto>(asAdmin)).Name);
    }

    [Fact]
    public async Task Admin_can_add_a_friend_but_not_a_stranger_or_an_existing_member()
    {
        var (admin, member1, _, group) = await GroupOfThreeAsync();
        var newFriend = await CreateUserAsync("newfriend");
        var stranger = await CreateUserAsync("stranger");
        await MakeFriendsAsync(admin, newFriend);

        var added = await admin.Client.PostAsJsonAsync($"/api/groups/{group.Id}/members", new { userId = newFriend.Id });
        var notFriend = await admin.Client.PostAsJsonAsync($"/api/groups/{group.Id}/members", new { userId = stranger.Id });
        var duplicate = await admin.Client.PostAsJsonAsync($"/api/groups/{group.Id}/members", new { userId = member1.Id });

        await EnsureStatusAsync(added, HttpStatusCode.Created);
        await ReadProblemAsync(notFriend, HttpStatusCode.Forbidden);
        await ReadProblemAsync(duplicate, HttpStatusCode.Conflict);
        Assert.Equal(4, (await MembersAsync(newFriend, group.Id)).Count);
    }

    [Fact]
    public async Task Removed_member_loses_access_to_the_group()
    {
        var (admin, member1, _, group) = await GroupOfThreeAsync();

        await EnsureStatusAsync(await admin.Client.DeleteAsync($"/api/groups/{group.Id}/members/{member1.Id}"), HttpStatusCode.NoContent);

        await ReadProblemAsync(await member1.Client.GetAsync($"/api/conversations/{group.Id}"), HttpStatusCode.NotFound);
        Assert.DoesNotContain(await GetAsync<List<ConversationDto>>(member1, "/api/conversations"), c => c.Id == group.Id);
    }

    [Fact]
    public async Task Members_cannot_remove_others()
    {
        var (admin, member1, _, group) = await GroupOfThreeAsync();

        var response = await member1.Client.DeleteAsync($"/api/groups/{group.Id}/members/{admin.Id}");

        await ReadProblemAsync(response, HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task The_last_admin_cannot_demote_themselves()
    {
        var (admin, _, _, group) = await GroupOfThreeAsync();

        var response = await admin.Client.PutAsJsonAsync($"/api/groups/{group.Id}/members/{admin.Id}/role", new { role = "Member" });

        var problem = await ReadProblemAsync(response, HttpStatusCode.Conflict);
        Assert.Equal("A group needs at least one admin.", problem.Detail);
    }

    [Fact]
    public async Task Promoted_member_gets_admin_rights()
    {
        var (admin, member1, member2, group) = await GroupOfThreeAsync();

        var promoted = await ReadAsync<GroupMemberDto>(
            await admin.Client.PutAsJsonAsync($"/api/groups/{group.Id}/members/{member1.Id}/role", new { role = "Admin" }));
        var removal = await member1.Client.DeleteAsync($"/api/groups/{group.Id}/members/{member2.Id}");

        Assert.Equal(ParticipantRole.Admin, promoted.Role);
        await EnsureStatusAsync(removal, HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task When_the_only_admin_leaves_the_longest_member_becomes_admin()
    {
        var (admin, member1, _, group) = await GroupOfThreeAsync();

        await EnsureStatusAsync(await admin.Client.PostAsync($"/api/groups/{group.Id}/leave", null), HttpStatusCode.NoContent);

        var members = await MembersAsync(member1, group.Id);
        Assert.Equal(2, members.Count);
        Assert.Single(members, m => m.Role == ParticipantRole.Admin);
        await ReadProblemAsync(await admin.Client.GetAsync($"/api/conversations/{group.Id}"), HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task When_the_last_member_leaves_the_group_is_deleted()
    {
        var (admin, member1, member2, group) = await GroupOfThreeAsync();

        await member1.Client.PostAsync($"/api/groups/{group.Id}/leave", null);
        await member2.Client.PostAsync($"/api/groups/{group.Id}/leave", null);
        await admin.Client.PostAsync($"/api/groups/{group.Id}/leave", null);

        Assert.False(Factory.WithDatabase(db => db.Conversations.Any(c => c.Id == group.Id)));
    }

    [Fact]
    public async Task Each_member_can_set_their_own_nickname()
    {
        var (_, member1, member2, group) = await GroupOfThreeAsync();

        var me = await ReadAsync<GroupMemberDto>(
            await member1.Client.PutAsJsonAsync($"/api/groups/{group.Id}/members/me/nickname", new { nickname = " Captain " }));

        Assert.Equal("Captain", me.Nickname);
        Assert.Equal("Captain", (await MembersAsync(member2, group.Id)).Single(m => m.User.Id == member1.Id).Nickname);
    }

    [Fact]
    public async Task Deleting_a_group_removes_it_for_everyone_with_its_messages()
    {
        var (admin, member1, _, group) = await GroupOfThreeAsync();
        await SendAsync(member1, group.Id, "soon gone");

        await ReadProblemAsync(await member1.Client.DeleteAsync($"/api/groups/{group.Id}"), HttpStatusCode.Forbidden);
        await EnsureStatusAsync(await admin.Client.DeleteAsync($"/api/groups/{group.Id}"), HttpStatusCode.NoContent);

        await ReadProblemAsync(await member1.Client.GetAsync($"/api/conversations/{group.Id}"), HttpStatusCode.NotFound);
        Assert.False(Factory.WithDatabase(db => db.Messages.Any(m => m.ConversationId == group.Id)));
    }

    [Fact]
    public async Task Group_endpoints_do_not_work_on_direct_chats()
    {
        var me = await CreateUserAsync();
        var friend = await CreateUserAsync("friend");
        await MakeFriendsAsync(me, friend);
        var chat = await StartChatAsync(me, friend);

        await ReadProblemAsync(await me.Client.GetAsync($"/api/groups/{chat.Id}/members"), HttpStatusCode.NotFound);
    }
}
