namespace NEText.Api.Entities;

public class LinkPreview
{
    public Guid Id { get; set; }

    public Guid MessageId { get; set; }
    public Message Message { get; set; } = null!;

    public string Url { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public string? Description { get; set; }

    public string? SiteName { get; set; }

    public string? ImageKey { get; set; }

    public string? ImageContentType { get; set; }

    public DateTime CreatedAtUtc { get; set; }
}
