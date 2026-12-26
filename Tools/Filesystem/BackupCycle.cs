namespace Filesystem;

/// <summary>
/// The Gandalf backup cycle: copies the previous version of a file to a
/// "backup" subfolder with a timestamp postfix and keeps at most three
/// older versions, removing the oldest one first.
/// </summary>
internal static class BackupCycle
{
    private const int MaxBackups = 3;

    /// <summary>
    /// Copies the current version of the file to the backup folder with a
    /// timestamp postfix, keeps at most MaxBackups versions and removes
    /// the oldest backup when the limit is exceeded. Ordering is by file
    /// name (which contains the timestamp), so the cycle is deterministic
    /// regardless of file-system timestamps.
    /// </summary>
    internal static void MakeBackup(FileInfo targetFile)
    {
        DirectoryInfo targetDir = targetFile.Directory!;
        DirectoryInfo backupDir = targetDir.CreateSubdirectory("backup");

        string timestamp = DateTime.Now.ToString("yyyy-MM-dd_HHmm");
        string nameWithoutExt = Path.GetFileNameWithoutExtension(targetFile.Name);
        string ext = targetFile.Extension;
        string backupName = $"{nameWithoutExt}_{timestamp}{ext}";
        string backupPath = Path.Combine(backupDir.FullName, backupName);

        // Two writes in the same minute would collide on the same backup
        // name. The Gandalf postfix format is fixed (yyyy-MM-dd_HHmm),
        // so on collision we add a counter to keep both versions.
        int collisionCounter = 2;
        while (File.Exists(backupPath))
        {
            backupPath = Path.Combine(
                backupDir.FullName,
                $"{nameWithoutExt}_{timestamp}_{collisionCounter}{ext}");
            collisionCounter++;
        }

        targetFile.CopyTo(backupPath, overwrite: false);

        // Keep at most MaxBackups older versions; remove the oldest ones.
        // The timestamp lives in the file name, so sorting by name (newest
        // first) is deterministic; the collision suffix _2 sorts after its
        // base name, keeping the ordering correct.
        List<FileInfo> backups = backupDir
            .EnumerateFiles($"{nameWithoutExt}_*{ext}")
            .OrderByDescending(f => f.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        // Recycle-bin semantics: trimming stays reversible. Only files
        // matching the Gandalf postfix pattern take part; anything else
        // in the backup folder is ignored.
        while (backups.Count > MaxBackups)
        {
            FileInfo oldest = backups[backups.Count - 1];
            RecycleBin.SendToRecycleBin(oldest.FullName);
            Console.WriteLine($"Backup cleanup: recycled {oldest.Name}.");
            backups.RemoveAt(backups.Count - 1);
        }

        Console.WriteLine($"Backup cleanup: {backups.Count} backup(s) kept for {targetFile.Name}.");
    }
}
