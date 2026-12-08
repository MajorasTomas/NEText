using NEText.Api.Dtos;

namespace NEText.Api.Hubs;

public interface IChatClient
{
    Task MessageCreated(MessageDto message);

    Task MessageUpdated(MessageDto message);

    Task ConversationsChanged();

    Task FriendsChanged();

    Task ConversationRead(ConversationReadDto read);

    Task UserTyping(TypingDto typing);

    Task PresenceChanged(PresenceDto presence);
}
