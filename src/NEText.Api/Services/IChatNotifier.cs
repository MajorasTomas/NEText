using NEText.Api.Dtos;

namespace NEText.Api.Services;

public interface IChatNotifier
{
    Task MessageCreatedAsync(MessageDto message);

    Task MessageUpdatedAsync(MessageDto message);

    Task ConversationsChangedAsync(IEnumerable<Guid> userIds);

    Task FriendsChangedAsync(IEnumerable<Guid> userIds);

    Task ConversationReadAsync(ConversationReadDto read, IEnumerable<Guid> userIds);

    Task<List<Guid>> GetParticipantIdsAsync(Guid conversationId);

    Task<List<Guid>> GetContactIdsAsync(Guid userId);
}
