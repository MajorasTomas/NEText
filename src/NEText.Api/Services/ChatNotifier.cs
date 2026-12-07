using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using NEText.Api.Data;
using NEText.Api.Dtos;
using NEText.Api.Hubs;

namespace NEText.Api.Services;

public class ChatNotifier : IChatNotifier
{
    private readonly AppDbContext _db;
    private readonly IHubContext<ChatHub, IChatClient> _hub;

    public ChatNotifier(AppDbContext db, IHubContext<ChatHub, IChatClient> hub)
    {
        _db = db;
        _hub = hub;
    }

    public async Task MessageCreatedAsync(MessageDto message)
    {
        var participants = await GetParticipantIdsAsync(message.ConversationId);
        await _hub.Clients.Users(ToStrings(participants)).MessageCreated(message);
    }

    public async Task MessageUpdatedAsync(MessageDto message)
    {
        var participants = await GetParticipantIdsAsync(message.ConversationId);
        await _hub.Clients.Users(ToStrings(participants)).MessageUpdated(message);
    }

    public Task ConversationsChangedAsync(IEnumerable<Guid> userIds) =>
        _hub.Clients.Users(ToStrings(userIds)).ConversationsChanged();

    public Task FriendsChangedAsync(IEnumerable<Guid> userIds) =>
        _hub.Clients.Users(ToStrings(userIds)).FriendsChanged();

    public Task<List<Guid>> GetParticipantIdsAsync(Guid conversationId) =>
        _db.ConversationParticipants
            .Where(p => p.ConversationId == conversationId)
            .Select(p => p.UserId)
            .ToListAsync();

    private static List<string> ToStrings(IEnumerable<Guid> ids) =>
        ids.Distinct().Select(id => id.ToString()).ToList();
}
