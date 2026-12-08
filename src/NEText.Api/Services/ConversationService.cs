using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using NEText.Api.Data;
using NEText.Api.Dtos;
using NEText.Api.Entities;
using NEText.Api.Errors;
using NEText.Api.Storage;

namespace NEText.Api.Services;

public class ConversationService : IConversationService
{
    public static readonly IReadOnlyList<string> Reactions = ["👍", "❤️", "😂", "😮", "😢", "😡"];

    private readonly AppDbContext _db;
    private readonly IFriendService _friends;
    private readonly IChatNotifier _notifier;
    private readonly IAttachmentService _attachments;

    public ConversationService(AppDbContext db, IFriendService friends, IChatNotifier notifier, IAttachmentService attachments)
    {
        _db = db;
        _friends = friends;
        _notifier = notifier;
        _attachments = attachments;
    }

    private static readonly Expression<Func<Message, MessageDto>> ToMessageDto = m => new MessageDto(
        m.Id,
        m.ConversationId,
        m.SenderId,
        m.Sender.Username,
        Avatars.UrlFor(m.Sender.AvatarId),
        m.DeletedAtUtc == null ? m.Text : null,
        m.SentAtUtc,
        m.EditedAtUtc,
        m.DeletedAtUtc != null)
    {
        ReplyTo = m.DeletedAtUtc == null && m.ReplyTo != null
            ? new ReplyPreviewDto(
                m.ReplyTo.Id,
                m.ReplyTo.SenderId,
                m.ReplyTo.Sender.Username,
                m.ReplyTo.DeletedAtUtc == null ? m.ReplyTo.Text : null,
                m.ReplyTo.DeletedAtUtc != null,
                m.ReplyTo.Attachments.Count,
                m.ReplyTo.Attachments.Any(a => a.ContentType.StartsWith("audio/")))
            : null
    };

    public async Task<(ConversationDto Conversation, bool Created)> StartAsync(Guid myId, Guid otherUserId)
    {
        if (otherUserId == myId)
        {
            throw new BadRequestException("You can't start a conversation with yourself.");
        }
        if (!await _db.Users.AnyAsync(u => u.Id == otherUserId))
        {
            throw new NotFoundException($"User '{otherUserId}' was not found.");
        }

        var existingId = await _db.Conversations
            .Where(c => c.Type == ConversationType.Direct
                        && c.Participants.Any(p => p.UserId == myId)
                        && c.Participants.Any(p => p.UserId == otherUserId))
            .Select(c => (Guid?)c.Id)
            .FirstOrDefaultAsync();

        if (existingId is Guid id)
        {
            return (await GetAsync(myId, id), false);
        }

        if (!await _friends.AreFriendsAsync(myId, otherUserId))
        {
            throw new ForbiddenException("You can only start conversations with friends.");
        }

        var now = DateTime.UtcNow;
        var conversation = new Conversation
        {
            Id = Guid.CreateVersion7(),
            Type = ConversationType.Direct,
            CreatedAtUtc = now,
            Participants = new List<ConversationParticipant>
            {
                new() { UserId = myId, JoinedAtUtc = now },
                new() { UserId = otherUserId, JoinedAtUtc = now }
            }
        };

        _db.Conversations.Add(conversation);
        await _db.SaveChangesAsync();
        await _notifier.ConversationsChangedAsync([myId, otherUserId]);

        return (await GetAsync(myId, conversation.Id), true);
    }

    public async Task<List<ConversationDto>> GetMyConversationsAsync(Guid myId, ConversationType? type)
    {
        return await WithAttachmentsAsync(await QueryConversations(myId, type: type).ToListAsync());
    }

    public async Task<ConversationDto> GetAsync(Guid myId, Guid conversationId)
    {
        var conversation = await QueryConversations(myId, conversationId).FirstOrDefaultAsync()
            ?? throw new NotFoundException("Conversation not found.");
        return (await WithAttachmentsAsync([conversation]))[0];
    }

    public async Task MarkAsReadAsync(Guid myId, Guid conversationId)
    {
        var me = await FindMyParticipationAsync(myId, conversationId);
        var now = DateTime.UtcNow;
        me.LastReadAtUtc = now;
        await _db.SaveChangesAsync();
        await _notifier.ConversationsChangedAsync([myId]);

        var others = (await _notifier.GetParticipantIdsAsync(conversationId)).Where(id => id != myId);
        await _notifier.ConversationReadAsync(new ConversationReadDto(conversationId, myId, now), others);
    }

    public async Task<List<MessageDto>> GetMessagesAsync(Guid myId, Guid conversationId, MessageListQuery options)
    {
        var me = await FindMyParticipationAsync(myId, conversationId);

        var query = _db.Messages.Where(m => m.ConversationId == conversationId);

        if (!options.IncludeDeleted)
        {
            query = query.Where(m => m.DeletedAtUtc == null);
        }

        if (options.UnreadOnly)
        {
            query = query.Where(m => m.SenderId != myId && m.DeletedAtUtc == null);
            if (me.LastReadAtUtc is DateTime lastRead)
            {
                query = query.Where(m => m.SentAtUtc > lastRead);
            }
        }

        if (options.Before is Guid beforeId)
        {
            var cursor = await _db.Messages
                .Where(m => m.Id == beforeId && m.ConversationId == conversationId)
                .Select(m => (DateTime?)m.SentAtUtc)
                .FirstOrDefaultAsync()
                ?? throw new BadRequestException("'before' must be the id of a message in this conversation.");

            query = query.Where(m => m.SentAtUtc < cursor);
        }

        var messages = await query
            .OrderByDescending(m => m.SentAtUtc)
            .Take(options.Limit)
            .Select(ToMessageDto)
            .ToListAsync();
        return await CompleteAsync(messages);
    }

    public async Task<List<MessageDto>> SearchMessagesAsync(Guid myId, Guid conversationId, string query, int limit)
    {
        await FindMyParticipationAsync(myId, conversationId);

        var trimmed = query.Trim();
        if (trimmed.Length < 2)
        {
            throw new BadRequestException("Search for at least 2 characters.");
        }

        var pattern = "%" + trimmed.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
        var messages = await _db.Messages
            .Where(m => m.ConversationId == conversationId
                        && m.DeletedAtUtc == null
                        && EF.Functions.ILike(m.Text, pattern, "\\"))
            .OrderByDescending(m => m.SentAtUtc)
            .Take(limit)
            .Select(ToMessageDto)
            .ToListAsync();
        return await CompleteAsync(messages);
    }

    public Task<MessageDto> SendMessageAsync(Guid myId, Guid conversationId, string? text, Guid? replyToMessageId = null,
        IReadOnlyList<IFormFile>? images = null)
    {
        images ??= [];
        return SendAsync(myId, conversationId, text, images.Count > 0, replyToMessageId,
            messageId => _attachments.StoreImagesAsync(messageId, images));
    }

    public Task<MessageDto> SendVoiceAsync(Guid myId, Guid conversationId, IFormFile audio, int? durationMs, Guid? replyToMessageId = null)
    {
        return SendAsync(myId, conversationId, null, true, replyToMessageId,
            async messageId => [await _attachments.StoreVoiceAsync(messageId, audio, durationMs)]);
    }

    public async Task<MessageDto> SetReactionAsync(Guid myId, Guid messageId, string emoji)
    {
        if (!Reactions.Contains(emoji))
        {
            throw new BadRequestException($"Reaction must be one of: {string.Join(" ", Reactions)}");
        }

        var message = await FindMessageAsync(myId, messageId);
        if (message.DeletedAtUtc is not null)
        {
            throw new ConflictException("This message was deleted.");
        }

        var reaction = await _db.MessageReactions.FirstOrDefaultAsync(r => r.MessageId == messageId && r.UserId == myId);
        if (reaction?.Emoji == emoji)
        {
            return await GetMessageDtoAsync(messageId);
        }
        if (reaction is null)
        {
            _db.MessageReactions.Add(new MessageReaction { MessageId = messageId, UserId = myId, Emoji = emoji, CreatedAtUtc = DateTime.UtcNow });
        }
        else
        {
            reaction.Emoji = emoji;
            reaction.CreatedAtUtc = DateTime.UtcNow;
        }
        await _db.SaveChangesAsync();

        var updated = await GetMessageDtoAsync(messageId);
        await _notifier.MessageUpdatedAsync(updated);
        return updated;
    }

    public async Task<MessageDto> RemoveReactionAsync(Guid myId, Guid messageId)
    {
        await FindMessageAsync(myId, messageId);

        var removed = await _db.MessageReactions
            .Where(r => r.MessageId == messageId && r.UserId == myId)
            .ExecuteDeleteAsync();

        var updated = await GetMessageDtoAsync(messageId);
        if (removed > 0)
        {
            await _notifier.MessageUpdatedAsync(updated);
        }
        return updated;
    }

    private async Task<MessageDto> SendAsync(Guid myId, Guid conversationId, string? text, bool textIsOptional,
        Guid? replyToMessageId, Func<Guid, Task<List<Attachment>>> storeFiles)
    {
        var me = await FindMyParticipationAsync(myId, conversationId);
        var trimmed = textIsOptional ? (text ?? "").Trim() : RequireText(text ?? "");
        var conversation = await _db.Conversations.SingleAsync(c => c.Id == conversationId);

        if (conversation.Type == ConversationType.Direct)
        {
            var otherUserId = await _db.ConversationParticipants
                .Where(p => p.ConversationId == conversationId && p.UserId != myId)
                .Select(p => p.UserId)
                .SingleAsync();

            if (!await _friends.AreFriendsAsync(myId, otherUserId))
            {
                throw new ForbiddenException("You are no longer friends with this user, so you can't send new messages.");
            }
        }

        if (replyToMessageId is Guid replyId)
        {
            var original = await _db.Messages
                               .Where(m => m.Id == replyId && m.ConversationId == conversationId)
                               .Select(m => new { m.DeletedAtUtc })
                               .FirstOrDefaultAsync()
                           ?? throw new BadRequestException("You can only reply to a message in this conversation.");
            if (original.DeletedAtUtc is not null)
            {
                throw new BadRequestException("You can't reply to a deleted message.");
            }
        }

        var now = DateTime.UtcNow;
        var message = new Message
        {
            Id = Guid.CreateVersion7(),
            ConversationId = conversationId,
            SenderId = myId,
            Text = trimmed,
            SentAtUtc = now,
            ReplyToMessageId = replyToMessageId
        };
        _db.Messages.Add(message);
        message.Attachments.AddRange(await storeFiles(message.Id));

        conversation.LastMessageAtUtc = now;
        me.LastReadAtUtc = now;

        try
        {
            await _db.SaveChangesAsync();
        }
        catch
        {
            _attachments.DeleteFiles(message.Attachments.SelectMany(a => new[] { a.StorageKey, a.ThumbnailKey }));
            throw;
        }

        var sent = await GetMessageDtoAsync(message.Id);
        await _notifier.MessageCreatedAsync(sent);
        return sent;
    }

    public async Task<MessageDto> EditMessageAsync(Guid myId, Guid messageId, string text)
    {
        var message = await FindMessageAsync(myId, messageId);

        if (message.SenderId != myId)
        {
            throw new ForbiddenException("You can only edit your own messages.");
        }
        if (message.DeletedAtUtc is not null)
        {
            throw new ConflictException("This message was deleted.");
        }

        message.Text = RequireText(text);
        message.EditedAtUtc = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        var edited = await GetMessageDtoAsync(message.Id);
        await _notifier.MessageUpdatedAsync(edited);
        return edited;
    }

    public async Task DeleteMessageAsync(Guid myId, Guid messageId)
    {
        var message = await FindMessageAsync(myId, messageId);

        if (message.SenderId != myId)
        {
            throw new ForbiddenException("You can only delete your own messages.");
        }
        if (message.DeletedAtUtc is not null)
        {
            return;
        }

        var files = await _attachments.GetFileKeysForMessageAsync(message.Id);
        await _db.Attachments.Where(a => a.MessageId == message.Id).ExecuteDeleteAsync();
        await _db.MessageReactions.Where(r => r.MessageId == message.Id).ExecuteDeleteAsync();

        message.Text = string.Empty;
        message.DeletedAtUtc = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        _attachments.DeleteFiles(files);

        await _notifier.MessageUpdatedAsync(await GetMessageDtoAsync(message.Id));
    }

    private IQueryable<ConversationDto> QueryConversations(Guid myId, Guid? conversationId = null, ConversationType? type = null)
    {
        var mine = _db.ConversationParticipants.Where(p => p.UserId == myId);
        if (conversationId is Guid id)
        {
            mine = mine.Where(p => p.ConversationId == id);
        }
        if (type is ConversationType wanted)
        {
            mine = mine.Where(p => p.Conversation.Type == wanted);
        }

        return mine
            .OrderByDescending(p => p.Conversation.LastMessageAtUtc ?? p.Conversation.CreatedAtUtc)
            .Select(p => new ConversationDto(
                p.ConversationId,
                p.Conversation.Type,
                p.Conversation.Name,
                Avatars.UrlFor(p.Conversation.AvatarId),
                p.Conversation.Type == ConversationType.Direct
                    ? p.Conversation.Participants
                        .Where(other => other.UserId != myId)
                        .Select(other => new UserDto(other.User.Id, other.User.Username, other.User.CreatedAtUtc, Avatars.UrlFor(other.User.AvatarId)))
                        .FirstOrDefault()
                    : null,
                p.Conversation.Participants.Count,
                p.Conversation.Messages
                    .AsQueryable()
                    .OrderByDescending(m => m.SentAtUtc)
                    .Select(ToMessageDto)
                    .FirstOrDefault(),
                p.Conversation.Messages.Count(m =>
                    m.SenderId != myId
                    && m.DeletedAtUtc == null
                    && (p.LastReadAtUtc == null || m.SentAtUtc > p.LastReadAtUtc)),
                p.Conversation.CreatedAtUtc,
                p.Conversation.Participants
                    .Where(other => other.UserId != myId)
                    .OrderBy(other => other.User.Username)
                    .Select(other => new ReadReceiptDto(other.UserId, other.User.Username, other.LastReadAtUtc))
                    .ToList()));
    }

    private async Task<ConversationParticipant> FindMyParticipationAsync(Guid myId, Guid conversationId)
    {
        return await _db.ConversationParticipants
                   .FirstOrDefaultAsync(p => p.ConversationId == conversationId && p.UserId == myId)
               ?? throw new NotFoundException("Conversation not found.");
    }

    private async Task<Message> FindMessageAsync(Guid myId, Guid messageId)
    {
        return await _db.Messages
                   .FirstOrDefaultAsync(m => m.Id == messageId && m.Conversation.Participants.Any(p => p.UserId == myId))
               ?? throw new NotFoundException("Message not found.");
    }

    private async Task<MessageDto> GetMessageDtoAsync(Guid messageId)
    {
        var message = await _db.Messages.Where(m => m.Id == messageId).Select(ToMessageDto).SingleAsync();
        return (await CompleteAsync([message]))[0];
    }

    private async Task<List<MessageDto>> CompleteAsync(List<MessageDto> messages)
    {
        messages = await _attachments.IncludeAttachmentsAsync(messages);

        var ids = messages.Where(m => !m.IsDeleted).Select(m => m.Id).ToList();
        if (ids.Count == 0)
        {
            return messages;
        }

        var reactions = await _db.MessageReactions
            .Where(r => ids.Contains(r.MessageId))
            .OrderBy(r => r.CreatedAtUtc)
            .Select(r => new { r.MessageId, Reaction = new ReactionDto(r.UserId, r.User.Username, r.Emoji) })
            .ToListAsync();
        if (reactions.Count == 0)
        {
            return messages;
        }

        var byMessage = reactions.ToLookup(r => r.MessageId, r => r.Reaction);
        return messages
            .Select(m => byMessage.Contains(m.Id) ? m with { Reactions = byMessage[m.Id].ToList() } : m)
            .ToList();
    }

    private async Task<List<ConversationDto>> WithAttachmentsAsync(List<ConversationDto> conversations)
    {
        var lastMessages = conversations.Where(c => c.LastMessage is not null).Select(c => c.LastMessage!).ToList();
        var withAttachments = (await _attachments.IncludeAttachmentsAsync(lastMessages)).ToDictionary(m => m.Id);
        return conversations
            .Select(c => c.LastMessage is null ? c : c with { LastMessage = withAttachments[c.LastMessage.Id] })
            .ToList();
    }

    private static string RequireText(string text)
    {
        var trimmed = text.Trim();
        return trimmed.Length > 0 ? trimmed : throw new BadRequestException("Message text can't be empty.");
    }
}
