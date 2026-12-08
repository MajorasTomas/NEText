using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using NEText.Api.Data;
using NEText.Api.Dtos;
using NEText.Api.Services;

namespace NEText.Api.Hubs;

[Authorize]
public class ChatHub : Hub<IChatClient>
{
    private readonly AppDbContext _db;
    private readonly IChatNotifier _notifier;
    private readonly PresenceTracker _presence;

    public ChatHub(AppDbContext db, IChatNotifier notifier, PresenceTracker presence)
    {
        _db = db;
        _notifier = notifier;
        _presence = presence;
    }

    private Guid MyId => Guid.Parse(Context.UserIdentifier!);

    public override async Task OnConnectedAsync()
    {
        if (_presence.Connect(MyId))
        {
            await AnnouncePresenceAsync(null);
        }
        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        if (_presence.Disconnect(MyId))
        {
            var now = DateTime.UtcNow;
            var myId = MyId;
            await _db.Users.Where(u => u.Id == myId).ExecuteUpdateAsync(s => s.SetProperty(u => u.LastSeenAtUtc, now));
            await AnnouncePresenceAsync(now);
        }
        await base.OnDisconnectedAsync(exception);
    }

    public async Task<List<PresenceDto>> GetPresence()
    {
        var contactIds = await _notifier.GetContactIdsAsync(MyId);
        var lastSeen = await _db.Users
            .Where(u => contactIds.Contains(u.Id) && u.DeletedAtUtc == null)
            .Select(u => new { u.Id, u.LastSeenAtUtc })
            .ToListAsync();

        return lastSeen
            .Select(u => new PresenceDto(u.Id, _presence.IsOnline(u.Id), u.LastSeenAtUtc))
            .ToList();
    }

    public async Task Typing(Guid conversationId)
    {
        var myId = MyId;
        var participants = await _db.ConversationParticipants
            .Where(p => p.ConversationId == conversationId)
            .Select(p => new { p.UserId, p.User.Username })
            .ToListAsync();

        var me = participants.FirstOrDefault(p => p.UserId == myId)
                 ?? throw new HubException("Conversation not found.");

        var others = participants.Where(p => p.UserId != myId).Select(p => p.UserId.ToString()).ToList();
        await Clients.Users(others).UserTyping(new TypingDto(conversationId, myId, me.Username));
    }

    private async Task AnnouncePresenceAsync(DateTime? lastSeenAtUtc)
    {
        var myId = MyId;
        var contactIds = await _notifier.GetContactIdsAsync(myId);
        var isOnline = _presence.IsOnline(myId);
        var presence = new PresenceDto(myId, isOnline, isOnline ? null : lastSeenAtUtc ?? DateTime.UtcNow);
        await Clients.Users(contactIds.Select(id => id.ToString()).ToList()).PresenceChanged(presence);
    }
}
