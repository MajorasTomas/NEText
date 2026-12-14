namespace NEText.Api.Entities;

public class Poll
{
    public Guid Id { get; set; }

    public Guid MessageId { get; set; }
    public Message Message { get; set; } = null!;

    public bool AllowMultiple { get; set; }

    public List<PollOption> Options { get; set; } = new();
}

public class PollOption
{
    public Guid Id { get; set; }

    public Guid PollId { get; set; }
    public Poll Poll { get; set; } = null!;

    public string Text { get; set; } = string.Empty;

    public int Position { get; set; }

    public List<PollVote> Votes { get; set; } = new();
}

public class PollVote
{
    public Guid PollOptionId { get; set; }
    public PollOption PollOption { get; set; } = null!;

    public Guid UserId { get; set; }
    public User User { get; set; } = null!;

    public DateTime VotedAtUtc { get; set; }
}
