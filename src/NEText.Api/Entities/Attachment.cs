namespace NEText.Api.Entities;

public class Attachment
{
    public Guid Id { get; set; }

    public Guid MessageId { get; set; }
    public Message Message { get; set; } = null!;

    public string FileName { get; set; } = string.Empty;

    public string ContentType { get; set; } = string.Empty;

    public long SizeBytes { get; set; }

    public int Width { get; set; }

    public int Height { get; set; }

    public string StorageKey { get; set; } = string.Empty;

    public string ThumbnailKey { get; set; } = string.Empty;

    public int? DurationMs { get; set; }

    public DateTime CreatedAtUtc { get; set; }
}
