namespace Filesystem;

/// <summary>
/// Decoding and validation of the base64 payloads that fs.exe receives.
/// </summary>
internal static class Base64Codec
{
    /// <summary>Decodes base64 text, reporting which input was invalid.</summary>
    internal static byte[] DecodeBase64(string text, string sourceLabel)
    {
        try
        {
            return Convert.FromBase64String(text);
        }
        catch (FormatException)
        {
            throw new InvalidOperationException($"{sourceLabel} is not a valid base64 string.");
        }
    }

    /// <summary>Checks that a chunk keeps the staging file a valid base64 stream.</summary>
    internal static void ValidateChunk(string chunk)
    {
        if (chunk.Length == 0 || chunk.Length % 4 != 0)
        {
            throw new InvalidOperationException("-p chunk length must be a positive multiple of 4 characters.");
        }

        foreach (char c in chunk)
        {
            bool ok = (c >= 'A' && c <= 'Z')
                   || (c >= 'a' && c <= 'z')
                   || (c >= '0' && c <= '9')
                   || c == '+' || c == '/' || c == '=';

            if (!ok)
            {
                throw new InvalidOperationException($"-p chunk contains invalid base64 character '{c}'.");
            }
        }
    }
}
