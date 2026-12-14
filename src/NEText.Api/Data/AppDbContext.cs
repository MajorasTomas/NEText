using Microsoft.EntityFrameworkCore;
using NEText.Api.Entities;

namespace NEText.Api.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    public DbSet<User> Users => Set<User>();
    public DbSet<FriendRequest> FriendRequests => Set<FriendRequest>();
    public DbSet<Conversation> Conversations => Set<Conversation>();
    public DbSet<ConversationParticipant> ConversationParticipants => Set<ConversationParticipant>();
    public DbSet<Message> Messages => Set<Message>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<UserBlock> UserBlocks => Set<UserBlock>();
    public DbSet<Attachment> Attachments => Set<Attachment>();
    public DbSet<MessageReaction> MessageReactions => Set<MessageReaction>();
    public DbSet<MessageMention> MessageMentions => Set<MessageMention>();
    public DbSet<Poll> Polls => Set<Poll>();
    public DbSet<PollOption> PollOptions => Set<PollOption>();
    public DbSet<PollVote> PollVotes => Set<PollVote>();
    public DbSet<LinkPreview> LinkPreviews => Set<LinkPreview>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<User>(entity =>
        {
            entity.HasKey(user => user.Id);

            entity.Property(user => user.Username).HasMaxLength(32);
            entity.Property(user => user.Email).HasMaxLength(254);

            entity.HasIndex(user => user.Username).IsUnique();
            entity.HasIndex(user => user.Email).IsUnique();
            entity.HasIndex(user => user.AvatarId).IsUnique();
        });

        modelBuilder.Entity<FriendRequest>(entity =>
        {
            entity.HasKey(request => request.Id);

            entity.HasOne(request => request.From)
                .WithMany()
                .HasForeignKey(request => request.FromUserId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(request => request.To)
                .WithMany()
                .HasForeignKey(request => request.ToUserId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.Property(request => request.Status)
                .HasConversion<string>()
                .HasMaxLength(16);

            entity.HasIndex(request => new { request.FromUserId, request.ToUserId }).IsUnique();

            entity.HasIndex(request => request.ToUserId);
        });

        modelBuilder.Entity<Conversation>(entity =>
        {
            entity.HasKey(conversation => conversation.Id);

            entity.Property(conversation => conversation.Type)
                .HasConversion<string>()
                .HasMaxLength(16);

            entity.Property(conversation => conversation.Name).HasMaxLength(64);

            entity.HasIndex(conversation => conversation.AvatarId).IsUnique();

            entity.Property(conversation => conversation.InviteCode).HasMaxLength(32);
            entity.HasIndex(conversation => conversation.InviteCode).IsUnique();
        });

        modelBuilder.Entity<ConversationParticipant>(entity =>
        {
            entity.HasKey(participant => new { participant.ConversationId, participant.UserId });

            entity.Property(participant => participant.Role)
                .HasConversion<string>()
                .HasMaxLength(16);

            entity.Property(participant => participant.Nickname).HasMaxLength(32);

            entity.HasOne(participant => participant.Conversation)
                .WithMany(conversation => conversation.Participants)
                .HasForeignKey(participant => participant.ConversationId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(participant => participant.User)
                .WithMany()
                .HasForeignKey(participant => participant.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(participant => participant.UserId);
        });

        modelBuilder.Entity<Message>(entity =>
        {
            entity.HasKey(message => message.Id);

            entity.Property(message => message.Text).HasMaxLength(4000);

            entity.HasOne(message => message.Conversation)
                .WithMany(conversation => conversation.Messages)
                .HasForeignKey(message => message.ConversationId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(message => message.Sender)
                .WithMany()
                .HasForeignKey(message => message.SenderId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(message => message.ReplyTo)
                .WithMany()
                .HasForeignKey(message => message.ReplyToMessageId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasIndex(message => new { message.ConversationId, message.SentAtUtc });
        });

        modelBuilder.Entity<MessageMention>(entity =>
        {
            entity.HasKey(mention => new { mention.MessageId, mention.UserId });

            entity.HasOne(mention => mention.Message)
                .WithMany(message => message.Mentions)
                .HasForeignKey(mention => mention.MessageId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(mention => mention.User)
                .WithMany()
                .HasForeignKey(mention => mention.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(mention => mention.UserId);
        });

        modelBuilder.Entity<Poll>(entity =>
        {
            entity.HasKey(poll => poll.Id);

            entity.HasOne(poll => poll.Message)
                .WithOne(message => message.Poll)
                .HasForeignKey<Poll>(poll => poll.MessageId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(poll => poll.MessageId).IsUnique();
        });

        modelBuilder.Entity<PollOption>(entity =>
        {
            entity.HasKey(option => option.Id);

            entity.Property(option => option.Text).HasMaxLength(100);

            entity.HasOne(option => option.Poll)
                .WithMany(poll => poll.Options)
                .HasForeignKey(option => option.PollId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(option => option.PollId);
        });

        modelBuilder.Entity<PollVote>(entity =>
        {
            entity.HasKey(vote => new { vote.PollOptionId, vote.UserId });

            entity.HasOne(vote => vote.PollOption)
                .WithMany(option => option.Votes)
                .HasForeignKey(vote => vote.PollOptionId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(vote => vote.User)
                .WithMany()
                .HasForeignKey(vote => vote.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(vote => vote.UserId);
        });

        modelBuilder.Entity<LinkPreview>(entity =>
        {
            entity.HasKey(preview => preview.Id);

            entity.Property(preview => preview.Url).HasMaxLength(2048);
            entity.Property(preview => preview.Title).HasMaxLength(200);
            entity.Property(preview => preview.Description).HasMaxLength(300);
            entity.Property(preview => preview.SiteName).HasMaxLength(100);
            entity.Property(preview => preview.ImageKey).HasMaxLength(100);
            entity.Property(preview => preview.ImageContentType).HasMaxLength(32);

            entity.HasOne(preview => preview.Message)
                .WithOne(message => message.LinkPreview)
                .HasForeignKey<LinkPreview>(preview => preview.MessageId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(preview => preview.MessageId).IsUnique();
        });

        modelBuilder.Entity<Attachment>(entity =>
        {
            entity.HasKey(attachment => attachment.Id);

            entity.Property(attachment => attachment.FileName).HasMaxLength(255);
            entity.Property(attachment => attachment.ContentType).HasMaxLength(128);
            entity.Property(attachment => attachment.StorageKey).HasMaxLength(100);
            entity.Property(attachment => attachment.ThumbnailKey).HasMaxLength(100);

            entity.HasOne(attachment => attachment.Message)
                .WithMany(message => message.Attachments)
                .HasForeignKey(attachment => attachment.MessageId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(attachment => attachment.MessageId);
        });

        modelBuilder.Entity<MessageReaction>(entity =>
        {
            entity.HasKey(reaction => new { reaction.MessageId, reaction.UserId });

            entity.Property(reaction => reaction.Emoji).HasMaxLength(16);

            entity.HasOne(reaction => reaction.Message)
                .WithMany(message => message.Reactions)
                .HasForeignKey(reaction => reaction.MessageId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(reaction => reaction.User)
                .WithMany()
                .HasForeignKey(reaction => reaction.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(reaction => reaction.UserId);
        });

        modelBuilder.Entity<RefreshToken>(entity =>
        {
            entity.HasKey(token => token.Id);

            entity.Property(token => token.TokenHash).HasMaxLength(64);
            entity.HasIndex(token => token.TokenHash).IsUnique();

            entity.HasOne(token => token.User)
                .WithMany()
                .HasForeignKey(token => token.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(token => token.UserId);
        });

        modelBuilder.Entity<UserBlock>(entity =>
        {
            entity.HasKey(block => new { block.BlockerId, block.BlockedId });

            entity.HasOne(block => block.Blocker)
                .WithMany()
                .HasForeignKey(block => block.BlockerId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(block => block.Blocked)
                .WithMany()
                .HasForeignKey(block => block.BlockedId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(block => block.BlockedId);
        });
    }
}
