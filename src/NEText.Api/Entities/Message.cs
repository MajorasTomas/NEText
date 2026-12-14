namespace NEText.Api.Entities;

public class Message
{
    public Guid Id { get; set; }

    public Guid ConversationId { get; set; }
    public Conversation Conversation { get; set; } = null!;

    public Guid SenderId { get; set; }
    public User Sender { get; set; } = null!;

    public string Text { get; set; } = string.Empty;

    public DateTime SentAtUtc { get; set; }
    public DateTime? EditedAtUtc { get; set; }

    public DateTime? DeletedAtUtc { get; set; }

    public Guid? ReplyToMessageId { get; set; }
    public Message? ReplyTo { get; set; }

    public bool IsForwarded { get; set; }

    public DateTime? PinnedAtUtc { get; set; }

    public List<Attachment> Attachments { get; set; } = new();

    public List<MessageReaction> Reactions { get; set; } = new();

    public List<MessageMention> Mentions { get; set; } = new();

    public Poll? Poll { get; set; }

    public LinkPreview? LinkPreview { get; set; }
}
