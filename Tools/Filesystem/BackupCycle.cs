namespace Filesystem;

/// <summary>
/// The Gandalf backup cycle: copies the previous version of a file to a
/// "backup" subfolder with a timestamp postfix and keeps at most three
/// older versions, removing the oldest one first. Also reports the
/// current backup status of a target file without changing anything.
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

    /// <summary>
    /// Lists the backups a target file currently has, without changing
    /// anything (issue #8). Only files matching the Gandalf postfix
    /// pattern <name>_<yyyy-MM-dd_HHmm>[_<counter>]<ext> count, mirroring
    /// the trimming rules of MakeBackup; anything else in the backup
    /// folder is ignored. Newest-first ordering, identical to MakeBackup's
    /// trimming view.
    /// </summary>
    internal static List<FileInfo> GetBackupStatus(FileInfo targetFile)
    {
        DirectoryInfo targetDir = targetFile.Directory!;
        DirectoryInfo backupDir = new(Path.Combine(targetDir.FullName, "backup"));

        if (!backupDir.Exists)
        {
            return new List<FileInfo>();
        }

        string nameWithoutExt = Path.GetFileNameWithoutExtension(targetFile.Name);
        string ext = targetFile.Extension;

        return backupDir
            .EnumerateFiles($"{nameWithoutExt}_*{ext}")
            .Where(f => IsGandalfPostfix(f.Name, nameWithoutExt, ext))
            .OrderByDescending(f => f.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// True when a backup file name follows the Gandalf postfix pattern:
    /// <name>_<yyyy-MM-dd_HHmm>[_<counter>]<ext>. The timestamp must be
    /// digits and dashes in the fixed shape yyyy-MM-dd_HHmm; an optional
    /// trailing underscore plus digits is the collision counter added by
    /// MakeBackup. The HHmm part of the timestamp is digits too, so the
    /// counter split is only attempted when the full remainder is NOT
    /// itself a valid timestamp (otherwise _0900 would be mistaken for a
    /// counter).
    /// </summary>
    private static bool IsGandalfPostfix(string fileName, string nameWithoutExt, string ext)
    {
        // Strip the leading <name>_ prefix.
        if (!fileName.StartsWith(nameWithoutExt + "_", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string remainder = fileName.Substring(nameWithoutExt.Length + 1);

        // Strip the extension (case-insensitive, same as EnumerateFiles pattern).
        if (remainder.Length < ext.Length ||
            string.Compare(remainder[^ext.Length..], ext, StringComparison.OrdinalIgnoreCase) != 0)
        {
            return false;
        }

        remainder = remainder[..^ext.Length];

        // First try the whole remainder as the timestamp itself.
        if (IsTimestampShape(remainder))
        {
            return true;
        }

        // Otherwise split an optional collision counter (_<digits> at the
        // end) and try the remainder before it as the timestamp.
        int counterIndex = remainder.LastIndexOf('_');
        if (counterIndex <= 0)
        {
            return false;
        }

        string counter = remainder[(counterIndex + 1)..];
        if (counter.Length == 0 || !counter.All(char.IsDigit))
        {
            return false;
        }

        return IsTimestampShape(remainder[..counterIndex]);
    }

    /// <summary>True for exactly yyyy-MM-dd_HHmm (digits at fixed positions).</summary>
    private static bool IsTimestampShape(string s)
    {
        if (s.Length != 15)
        {
            return false;
        }

        for (int i = 0; i < 15; i++)
        {
            char c = s[i];
            if (i == 4 || i == 7)
            {
                if (c != '-') return false;
            }
            else if (i == 10)
            {
                if (c != '_') return false;
            }
            else if (!char.IsDigit(c))
            {
                return false;
            }
        }

        return true;
    }
}
