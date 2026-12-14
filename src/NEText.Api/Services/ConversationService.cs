using System.Linq.Expressions;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using NEText.Api.Data;
using NEText.Api.Dtos;
using NEText.Api.Entities;
using NEText.Api.Errors;
using NEText.Api.LinkPreviews;
using NEText.Api.Storage;

namespace NEText.Api.Services;

public partial class ConversationService : IConversationService
{
    public static readonly IReadOnlyList<string> Reactions = ["👍", "❤️", "😂", "😮", "😢", "😡"];

    public static readonly DateTime MutedForever = new(9999, 12, 31, 0, 0, 0, DateTimeKind.Utc);

    private const int MaxPollOptionLength = 100;

    private readonly AppDbContext _db;
    private readonly IFriendService _friends;
    private readonly IChatNotifier _notifier;
    private readonly IAttachmentService _attachments;
    private readonly LinkPreviewQueue _linkPreviews;

    public ConversationService(AppDbContext db, IFriendService friends, IChatNotifier notifier, IAttachmentService attachments,
        LinkPreviewQueue linkPreviews)
    {
        _db = db;
        _friends = friends;
        _notifier = notifier;
        _attachments = attachments;
        _linkPreviews = linkPreviews;
    }

    [GeneratedRegex(@"(?<![\w.@])@([A-Za-z0-9_.]{1,32})")]
    private static partial Regex MentionPattern();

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
            ? new MessagePreviewDto(
                m.ReplyTo.Id,
                m.ReplyTo.SenderId,
                m.ReplyTo.Sender.Username,
                m.ReplyTo.DeletedAtUtc == null ? m.ReplyTo.Text : null,
                m.ReplyTo.DeletedAtUtc != null,
                m.ReplyTo.Attachments.Count,
                m.ReplyTo.Attachments.Any(a => a.ContentType.StartsWith("audio/")),
                m.ReplyTo.Attachments.Any(a => !a.ContentType.StartsWith("audio/") && !a.ContentType.StartsWith("image/")))
            : null,
        IsForwarded = m.IsForwarded,
        PinnedAtUtc = m.DeletedAtUtc == null ? m.PinnedAtUtc : null,
        LinkPreview = m.DeletedAtUtc == null && m.LinkPreview != null
            ? new LinkPreviewDto(
                m.LinkPreview.Url,
                m.LinkPreview.Title,
                m.LinkPreview.Description,
                m.LinkPreview.SiteName,
                LinkPreviewService.ImageUrlFor(m.LinkPreview.Id, m.LinkPreview.ImageKey))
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

    public async Task<ConversationDto> MuteAsync(Guid myId, Guid conversationId, int? minutes)
    {
        var me = await FindMyParticipationAsync(myId, conversationId);
        me.MutedUntilUtc = minutes is int duration ? DateTime.UtcNow.AddMinutes(duration) : MutedForever;
        await _db.SaveChangesAsync();
        await _notifier.ConversationsChangedAsync([myId]);
        return await GetAsync(myId, conversationId);
    }

    public async Task<ConversationDto> UnmuteAsync(Guid myId, Guid conversationId)
    {
        var me = await FindMyParticipationAsync(myId, conversationId);
        if (me.MutedUntilUtc is not null)
        {
            me.MutedUntilUtc = null;
            await _db.SaveChangesAsync();
            await _notifier.ConversationsChangedAsync([myId]);
        }
        return await GetAsync(myId, conversationId);
    }

    public async Task<List<MessageDto>> GetPinnedMessagesAsync(Guid myId, Guid conversationId)
    {
        await FindMyParticipationAsync(myId, conversationId);

        var messages = await _db.Messages
            .Where(m => m.ConversationId == conversationId && m.PinnedAtUtc != null && m.DeletedAtUtc == null)
            .OrderByDescending(m => m.PinnedAtUtc)
            .Select(ToMessageDto)
            .ToListAsync();
        return await CompleteAsync(messages);
    }

    public async Task<MessageDto> PinAsync(Guid myId, Guid messageId)
    {
        var message = await FindMessageAsync(myId, messageId);
        if (message.DeletedAtUtc is not null)
        {
            throw new ConflictException("This message was deleted.");
        }

        if (message.PinnedAtUtc is null)
        {
            message.PinnedAtUtc = DateTime.UtcNow;
            await _db.SaveChangesAsync();
            return await NotifyPinChangedAsync(message);
        }
        return await LoadMessageAsync(messageId);
    }

    public async Task<MessageDto> UnpinAsync(Guid myId, Guid messageId)
    {
        var message = await FindMessageAsync(myId, messageId);
        if (message.PinnedAtUtc is not null)
        {
            message.PinnedAtUtc = null;
            await _db.SaveChangesAsync();
            return await NotifyPinChangedAsync(message);
        }
        return await LoadMessageAsync(messageId);
    }

    private async Task<MessageDto> NotifyPinChangedAsync(Message message)
    {
        var updated = await LoadMessageAsync(message.Id);
        await _notifier.MessageUpdatedAsync(updated);
        await _notifier.ConversationsChangedAsync(await _notifier.GetParticipantIdsAsync(message.ConversationId));
        return updated;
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
            async message => message.Attachments.AddRange(await _attachments.StoreImagesAsync(message.Id, images)));
    }

    public Task<MessageDto> SendFilesAsync(Guid myId, Guid conversationId, string? text, IReadOnlyList<IFormFile> files,
        Guid? replyToMessageId = null)
    {
        return SendAsync(myId, conversationId, text, files.Count > 0, replyToMessageId,
            async message => message.Attachments.AddRange(await _attachments.StoreFilesAsync(message.Id, files)));
    }

    public Task<MessageDto> SendVoiceAsync(Guid myId, Guid conversationId, IFormFile audio, int? durationMs, Guid? replyToMessageId = null)
    {
        return SendAsync(myId, conversationId, null, true, replyToMessageId,
            async message => message.Attachments.Add(await _attachments.StoreVoiceAsync(message.Id, audio, durationMs)));
    }

    public async Task<MessageDto> ForwardAsync(Guid myId, Guid messageId, Guid targetConversationId)
    {
        var original = await _db.Messages
                           .Include(m => m.Attachments)
                           .Include(m => m.Poll)
                           .FirstOrDefaultAsync(m => m.Id == messageId && m.Conversation.Participants.Any(p => p.UserId == myId))
                       ?? throw new NotFoundException("Message not found.");
        if (original.DeletedAtUtc is not null)
        {
            throw new ConflictException("This message was deleted.");
        }
        if (original.Poll is not null)
        {
            throw new BadRequestException("Polls can't be forwarded.");
        }

        var attachments = original.Attachments.OrderBy(a => a.Id).ToList();
        return await SendAsync(myId, targetConversationId, original.Text, attachments.Count > 0, null, async message =>
        {
            message.IsForwarded = true;
            message.Attachments.AddRange(await _attachments.CopyAsync(message.Id, attachments));
        });
    }

    public async Task<MessageDto> CreatePollAsync(Guid myId, Guid conversationId, string question, IReadOnlyList<string> options,
        bool allowMultiple)
    {
        var type = await _db.ConversationParticipants
                       .Where(p => p.ConversationId == conversationId && p.UserId == myId)
                       .Select(p => (ConversationType?)p.Conversation.Type)
                       .FirstOrDefaultAsync()
                   ?? throw new NotFoundException("Conversation not found.");
        if (type != ConversationType.Group)
        {
            throw new BadRequestException("Polls are only available in group chats.");
        }

        var choices = options.Select(option => (option ?? "").Trim()).ToList();
        if (choices.Count is < 2 or > 10)
        {
            throw new BadRequestException("A poll needs between 2 and 10 options.");
        }
        if (choices.Any(choice => choice.Length == 0))
        {
            throw new BadRequestException("Poll options can't be empty.");
        }
        if (choices.Any(choice => choice.Length > MaxPollOptionLength))
        {
            throw new BadRequestException($"Each poll option can be at most {MaxPollOptionLength} characters.");
        }
        if (choices.Distinct(StringComparer.OrdinalIgnoreCase).Count() != choices.Count)
        {
            throw new BadRequestException("Poll options must be different from each other.");
        }

        return await SendAsync(myId, conversationId, question, false, null, message =>
        {
            message.Poll = new Poll
            {
                Id = Guid.CreateVersion7(),
                AllowMultiple = allowMultiple,
                Options = choices
                    .Select((choice, index) => new PollOption { Id = Guid.CreateVersion7(), Text = choice, Position = index })
                    .ToList()
            };
            return Task.CompletedTask;
        });
    }

    public async Task<MessageDto> VoteAsync(Guid myId, Guid messageId, IReadOnlyList<Guid> optionIds)
    {
        var message = await FindMessageAsync(myId, messageId);
        if (message.DeletedAtUtc is not null)
        {
            throw new ConflictException("This message was deleted.");
        }

        var poll = await _db.Polls.Include(p => p.Options).FirstOrDefaultAsync(p => p.MessageId == messageId)
                   ?? throw new BadRequestException("This message is not a poll.");
        var pollOptionIds = poll.Options.Select(option => option.Id).ToList();
        var chosen = optionIds.Distinct().ToList();
        if (chosen.Any(id => !pollOptionIds.Contains(id)))
        {
            throw new BadRequestException("That option is not part of this poll.");
        }
        if (!poll.AllowMultiple && chosen.Count > 1)
        {
            throw new BadRequestException("This poll allows only one choice.");
        }

        await _db.PollVotes.Where(v => v.UserId == myId && pollOptionIds.Contains(v.PollOptionId)).ExecuteDeleteAsync();
        var now = DateTime.UtcNow;
        _db.PollVotes.AddRange(chosen.Select(id => new PollVote { PollOptionId = id, UserId = myId, VotedAtUtc = now }));
        await _db.SaveChangesAsync();

        var updated = await LoadMessageAsync(messageId);
        await _notifier.MessageUpdatedAsync(updated);
        return updated;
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
            return await LoadMessageAsync(messageId);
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

        var updated = await LoadMessageAsync(messageId);
        await _notifier.MessageUpdatedAsync(updated);
        return updated;
    }

    public async Task<MessageDto> RemoveReactionAsync(Guid myId, Guid messageId)
    {
        await FindMessageAsync(myId, messageId);

        var removed = await _db.MessageReactions
            .Where(r => r.MessageId == messageId && r.UserId == myId)
            .ExecuteDeleteAsync();

        var updated = await LoadMessageAsync(messageId);
        if (removed > 0)
        {
            await _notifier.MessageUpdatedAsync(updated);
        }
        return updated;
    }

    private async Task<MessageDto> SendAsync(Guid myId, Guid conversationId, string? text, bool textIsOptional,
        Guid? replyToMessageId, Func<Message, Task>? build = null)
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
        if (build is not null)
        {
            await build(message);
        }
        if (!message.IsForwarded)
        {
            message.Mentions.AddRange(await FindMentionsAsync(conversationId, myId, trimmed));
        }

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

        var sent = await LoadMessageAsync(message.Id);
        await _notifier.MessageCreatedAsync(sent);
        if (Links.FindFirstUrl(trimmed) is not null)
        {
            _linkPreviews.Enqueue(message.Id);
        }
        return sent;
    }

    private async Task<List<MessageMention>> FindMentionsAsync(Guid conversationId, Guid senderId, string text)
    {
        var names = MentionPattern().Matches(text)
            .Select(match => match.Groups[1].Value.ToLowerInvariant())
            .SelectMany(name => new[] { name, name.TrimEnd('.') })
            .Where(name => name.Length > 0)
            .Distinct()
            .ToList();
        if (names.Count == 0)
        {
            return [];
        }

        var userIds = await _db.ConversationParticipants
            .Where(p => p.ConversationId == conversationId && p.UserId != senderId && names.Contains(p.User.Username.ToLower()))
            .Select(p => p.UserId)
            .ToListAsync();
        return userIds.Select(userId => new MessageMention { UserId = userId }).ToList();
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
        if (await _db.Polls.AnyAsync(p => p.MessageId == messageId))
        {
            throw new BadRequestException("Polls can't be edited.");
        }

        message.Text = RequireText(text);
        message.EditedAtUtc = DateTime.UtcNow;

        await _db.MessageMentions.Where(mention => mention.MessageId == messageId).ExecuteDeleteAsync();
        foreach (var mention in await FindMentionsAsync(message.ConversationId, myId, message.Text))
        {
            mention.MessageId = messageId;
            _db.MessageMentions.Add(mention);
        }

        var url = Links.FindFirstUrl(message.Text)?.AbsoluteUri;
        var preview = await _db.LinkPreviews.FirstOrDefaultAsync(p => p.MessageId == messageId);
        var stalePreview = preview is not null && preview.Url != url ? preview : null;
        if (stalePreview is not null)
        {
            _db.LinkPreviews.Remove(stalePreview);
        }
        await _db.SaveChangesAsync();

        if (stalePreview?.ImageKey is string staleImage)
        {
            _attachments.DeleteFiles([staleImage]);
        }
        if (url is not null && url != preview?.Url)
        {
            _linkPreviews.Enqueue(messageId);
        }

        var edited = await LoadMessageAsync(message.Id);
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
        await _db.MessageMentions.Where(m => m.MessageId == message.Id).ExecuteDeleteAsync();
        await _db.Polls.Where(p => p.MessageId == message.Id).ExecuteDeleteAsync();
        await _db.LinkPreviews.Where(p => p.MessageId == message.Id).ExecuteDeleteAsync();

        var wasPinned = message.PinnedAtUtc is not null;
        message.Text = string.Empty;
        message.DeletedAtUtc = DateTime.UtcNow;
        message.PinnedAtUtc = null;
        await _db.SaveChangesAsync();
        _attachments.DeleteFiles(files);

        await _notifier.MessageUpdatedAsync(await LoadMessageAsync(message.Id));
        if (wasPinned)
        {
            await _notifier.ConversationsChangedAsync(await _notifier.GetParticipantIdsAsync(message.ConversationId));
        }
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

        var now = DateTime.UtcNow;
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
                    .ToList(),
                p.MutedUntilUtc > now ? p.MutedUntilUtc : null,
                p.Conversation.Messages
                    .Where(m => m.PinnedAtUtc != null && m.DeletedAtUtc == null)
                    .OrderByDescending(m => m.PinnedAtUtc)
                    .Select(m => new MessagePreviewDto(
                        m.Id,
                        m.SenderId,
                        m.Sender.Username,
                        m.Text,
                        false,
                        m.Attachments.Count,
                        m.Attachments.Any(a => a.ContentType.StartsWith("audio/")),
                        m.Attachments.Any(a => !a.ContentType.StartsWith("audio/") && !a.ContentType.StartsWith("image/"))))
                    .FirstOrDefault(),
                p.Conversation.Messages.Count(m => m.PinnedAtUtc != null && m.DeletedAtUtc == null)));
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

    public async Task<MessageDto> LoadMessageAsync(Guid messageId)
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

        var reactions = (await _db.MessageReactions
                .Where(r => ids.Contains(r.MessageId))
                .OrderBy(r => r.CreatedAtUtc)
                .Select(r => new { r.MessageId, Reaction = new ReactionDto(r.UserId, r.User.Username, r.Emoji) })
                .ToListAsync())
            .ToLookup(r => r.MessageId, r => r.Reaction);

        var mentions = (await _db.MessageMentions
                .Where(m => ids.Contains(m.MessageId))
                .OrderBy(m => m.User.Username)
                .Select(m => new { m.MessageId, User = new UserRefDto(m.UserId, m.User.Username) })
                .ToListAsync())
            .ToLookup(m => m.MessageId, m => m.User);

        var polls = (await _db.Polls
                .Where(p => ids.Contains(p.MessageId))
                .Select(p => new
                {
                    p.MessageId,
                    Poll = new PollDto(
                        p.AllowMultiple,
                        p.Options
                            .OrderBy(o => o.Position)
                            .Select(o => new PollOptionDto(
                                o.Id,
                                o.Text,
                                o.Votes
                                    .OrderBy(v => v.VotedAtUtc)
                                    .Select(v => new UserRefDto(v.UserId, v.User.Username))
                                    .ToList()))
                            .ToList())
                })
                .ToListAsync())
            .ToDictionary(p => p.MessageId, p => p.Poll);

        return messages
            .Select(m => m with
            {
                Reactions = reactions.Contains(m.Id) ? reactions[m.Id].ToList() : m.Reactions,
                Mentions = mentions.Contains(m.Id) ? mentions[m.Id].ToList() : m.Mentions,
                Poll = polls.GetValueOrDefault(m.Id)
            })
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
