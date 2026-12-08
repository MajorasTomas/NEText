using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using NEText.Api.Auth;

namespace NEText.Api.Storage;

public class AttachmentUrlSigner
{
    public const string Full = "content";
    public const string Thumbnail = "thumbnail";

    private static readonly TimeSpan Bucket = TimeSpan.FromHours(1);

    private readonly byte[] _key;
    private readonly TimeProvider _time;

    public AttachmentUrlSigner(IOptions<JwtOptions> jwt, TimeProvider time)
    {
        _key = SHA256.HashData(Encoding.UTF8.GetBytes("attachments:" + jwt.Value.Key));
        _time = time;
    }

    public string CreateUrl(Guid attachmentId, string variant)
    {
        var now = _time.GetUtcNow().ToUnixTimeSeconds();
        var bucket = (long)Bucket.TotalSeconds;
        var expires = (now / bucket + 2) * bucket;
        return $"/api/attachments/{attachmentId}/{variant}?expires={expires}&sig={Sign(attachmentId, variant, expires)}";
    }

    public bool IsValid(Guid attachmentId, string variant, long expires, string? signature)
    {
        if (signature is null || expires < _time.GetUtcNow().ToUnixTimeSeconds())
        {
            return false;
        }

        var expected = Encoding.ASCII.GetBytes(Sign(attachmentId, variant, expires));
        return CryptographicOperations.FixedTimeEquals(expected, Encoding.ASCII.GetBytes(signature));
    }

    public TimeSpan TimeLeft(long expires) =>
        TimeSpan.FromSeconds(Math.Max(0, expires - _time.GetUtcNow().ToUnixTimeSeconds()));

    private string Sign(Guid attachmentId, string variant, long expires) =>
        Base64Url.EncodeToString(HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes($"{attachmentId}:{variant}:{expires}")));
}
