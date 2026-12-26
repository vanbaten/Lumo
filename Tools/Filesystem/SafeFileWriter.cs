namespace Filesystem;

/// <summary>
/// Atomic file writing: the payload is first written to a temporary
/// file, verified there, and then moved into place. Uses the Gandalf
/// backup cycle when requested, before the target is replaced.
/// </summary>
internal static class SafeFileWriter
{
    /// <summary>
    /// Writes the payload atomically: first to a temporary file, verified
    /// there, then moved into place. Uses the Gandalf backup cycle when
    /// requested, before the target is replaced.
    /// </summary>
    internal static void WriteVerified(string fullPath, byte[] data, bool makeBackup)
    {
        FileInfo targetFile = new(fullPath);
        DirectoryInfo targetDir = targetFile.Directory!;

        if (!targetDir.Exists)
        {
            targetDir.Create();
        }

        if (targetFile.Exists && makeBackup)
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
    }
}
