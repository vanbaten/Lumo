namespace Filesystem;

/// <summary>
/// Atomic file writing: the payload is first written to a temporary
/// file, verified there, and then moved into place. Follows the Gandalf
/// backup cycle automatically (issue #21) when the target already
/// exists: the previous version is backed up before the replacement.
/// After the move the physical target size is verified against the
/// expected byte count (issue #12), so a silent truncation on disk can
/// never pass unnoticed.
/// </summary>
internal static class SafeFileWriter
{
    /// <summary>
    /// Writes the payload atomically: first to a temporary file, verified
    /// there, then moved into place. Follows the Gandalf backup cycle
    /// implicitly (issue #21: the caller no longer chooses): when the
    /// target already exists, the previous version is backed up first.
    /// </summary>
    internal static void WriteVerified(string fullPath, byte[] data)
    {
        FileInfo targetFile = new(fullPath);
        DirectoryInfo targetDir = targetFile.Directory!;

        if (!targetDir.Exists)
        {
            targetDir.Create();
        }

        if (targetFile.Exists)
        {
            BackupCycle.MakeBackup(targetFile);
        }

        string tempPath = fullPath + ".tmp";

        try
        {
            File.WriteAllBytes(tempPath, data);

            // Verification: refuse silent data loss. The temporary file
            // must be exactly as many bytes as we decoded.
            FileInfo written = new(tempPath);
            if (written.Length != data.Length)
            {
                throw new InvalidOperationException(
                    $"verification failed, wrote {written.Length} bytes but expected {data.Length}.");
            }

            if (targetFile.Exists)
            {
                File.Replace(tempPath, fullPath, destinationBackupFileName: null);
            }
            else
            {
                File.Move(tempPath, fullPath);
            }
        }
        finally
        {
            // A failed write must never leave a stray temporary file.
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }

        // Final layer (issue #12): the PHYSICAL target on disk must hold
        // exactly the decoded byte count. This catches OS-level sync or
        // flush anomalies that the .tmp check above cannot see.
        VerifyWrittenSize(fullPath, data.Length);
    }

    /// <summary>
    /// Verifies the physical size of the target file on disk against the
    /// expected byte count (issue #12). Throws with both numbers when
    /// they diverge; exit code 1 for the CLI, staging file intact so the
    /// caller can retry with -c or reset with -r.
    /// </summary>
    internal static void VerifyWrittenSize(string fullPath, long expectedBytes)
    {
        long actual = new FileInfo(fullPath).Length;

        if (actual != expectedBytes)
        {
            throw new InvalidOperationException(
                $"disk verification failed: target holds {actual} bytes on disk but {expectedBytes} bytes were decoded.");
        }
    }
}
