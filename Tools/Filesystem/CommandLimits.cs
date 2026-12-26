namespace Filesystem;

/// <summary>
/// Command-line limits that fs.exe communicates proactively (issue #11).
/// The Windows command line itself cannot hold arbitrarily long -d
/// payloads: CreateProcess rejects command lines of roughly 32k
/// characters with WinError 206, BEFORE fs.exe even starts. fs.exe
/// cannot see those failures, but it CAN refuse payloads that come
/// dangerously close, with a clear pointer to the chunking route.
/// </summary>
internal static class CommandLimits
{
    /// <summary>
    /// Maximum -d payload length fs.exe accepts in one shot. Chosen well
    /// below the ~32k CreateProcess ceiling: payloads near it only arrive
    /// when a caller builds the command line programmatically, and at that
    /// size the chunked -p/-c route is the correct answer anyway.
    /// </summary>
    internal const int MaxDPayloadLength = 30000;

    /// <summary>
    /// True when a -d payload exceeds MaxDPayloadLength characters.
    /// Separated from the message for testability (issue #11).
    /// </summary>
    internal static bool ExceedsDPayloadLimit(string base64Data)
    {
        return base64Data.Length > MaxDPayloadLength;
    }

    /// <summary>
    /// The refusal message for an oversized -d payload, with the limit and
    /// the actual length in the text (issue #11: the caller must learn
    /// that the payload, not the file name, is the problem, and that
    /// -p/-c chunking is the route).
    /// </summary>
    internal static string DPayloadLimitMessage(string base64Data)
    {
        return $"-d payload of {base64Data.Length} characters exceeds the one-shot limit of {MaxDPayloadLength}; use -p chunks plus -c to stage and commit instead (issue #11).";
    }
}
