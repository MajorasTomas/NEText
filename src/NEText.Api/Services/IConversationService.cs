using NEText.Api.Dtos;
using NEText.Api.Entities;

namespace NEText.Api.Services;

public interface IConversationService
{
    Task<(ConversationDto Conversation, bool Created)> StartAsync(Guid myId, Guid otherUserId);

    Task<List<ConversationDto>> GetMyConversationsAsync(Guid myId, ConversationType? type);

    Task<ConversationDto> GetAsync(Guid myId, Guid conversationId);

    Task MarkAsReadAsync(Guid myId, Guid conversationId);

    Task<List<MessageDto>> GetMessagesAsync(Guid myId, Guid conversationId, MessageListQuery options);

    Task<List<MessageDto>> SearchMessagesAsync(Guid myId, Guid conversationId, string query, int limit);

    Task<MessageDto> SendMessageAsync(Guid myId, Guid conversationId, string? text, Guid? replyToMessageId = null,
        IReadOnlyList<IFormFile>? images = null);

    Task<MessageDto> SendVoiceAsync(Guid myId, Guid conversationId, IFormFile audio, int? durationMs, Guid? replyToMessageId = null);

    Task<MessageDto> SetReactionAsync(Guid myId, Guid messageId, string emoji);

    Task<MessageDto> RemoveReactionAsync(Guid myId, Guid messageId);

    Task<MessageDto> EditMessageAsync(Guid myId, Guid messageId, string text);

    Task DeleteMessageAsync(Guid myId, Guid messageId);
}
