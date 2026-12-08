namespace NEText.Api.Storage;

public static class AudioFormat
{
    public static (string ContentType, string Extension)? Detect(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0x1A, 0x45, 0xDF, 0xA3]))
        {
            return ("audio/webm", ".webm");
        }
        if (bytes.StartsWith("OggS"u8))
        {
            return ("audio/ogg", ".ogg");
        }
        if (bytes.Length >= 12 && bytes[4..8].SequenceEqual("ftyp"u8))
        {
            return ("audio/mp4", ".m4a");
        }
        if (bytes.Length >= 12 && bytes.StartsWith("RIFF"u8) && bytes[8..12].SequenceEqual("WAVE"u8))
        {
            return ("audio/wav", ".wav");
        }
        if (bytes.StartsWith("ID3"u8) || (bytes.Length >= 2 && bytes[0] == 0xFF && (bytes[1] & 0xE0) == 0xE0))
        {
            return ("audio/mpeg", ".mp3");
        }
        return null;
    }
}
