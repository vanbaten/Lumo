namespace Filesystem;

/// <summary>
/// Console tool for writing base64-encoded data to files.
///
/// Usage:
///   fs -f <filename> -d <base64-data> [-b] [-n]
///       Write the decoded base64-data to the file in one shot.
///
///   fs -f <filename> -p <base64-chunk>
///       Append a base64 chunk to the staging file <filename>.part.
///       Needed when the data does not fit on one command line
///       (cmd limit ~8191 characters). Each chunk must be a multiple
///       of 4 characters; all chunks together must form exactly one
///       valid base64 string.
///
///   fs -f <filename> -c [-b] [-n]
///       Commit: decode the staging file, write the result to the
///       target file (with the Gandalf backup cycle) and remove the
///       staging file.
///
///   fs -f <filename> -r
///       Reset: remove the staging file so you can start over.
///
///   fs -f <filename> -x [-n]
///       Delete: move the file to the Windows recycle bin.
///       Combining -x with -b is rejected.
///
/// -f : filename, optionally with subfolders relative to the location
///      of the executable. Subfolders above the executable location
///      are rejected for security reasons.
///
/// -b : optional Gandalf backup. Valid with -d and -c.
///      With -b the tool follows the Gandalf backup strategy:
///   1. Older versions of a file are kept in a subfolder named "backup"
///      next to the file being written.
///   2. A backup is a copy of the previous version, made BEFORE the
///      original is overwritten or deleted.
///   3. Each backup gets the name of the original with a timestamp
///      postfix yyyy-MM-dd_HHmm placed before the file extension.
///   4. At most 3 older versions are kept per file; the oldest one is
///      removed as soon as a new backup is added.
///
/// -n : dry-run. Valid with -d, -c and -x. Reports what would happen
///      (bytes to write, backup that would be made, delete mode)
///      without writing, backing up or deleting anything.
///
/// Writes are atomic: the payload is first written to a temporary
/// file <filename>.tmp and verified there, then moved into place, so
/// a crash can never leave a half-written target file.
/// </summary>
public static class Program
{
    private const int MaxBackups = 3;

    public static int Main(string[] args)
    {
        string? fileName = null;
        string? base64Data = null;
        string? chunkData = null;
        bool commit = false;
        bool reset = false;
        bool delete = false;
        bool makeBackup = false;
        bool dryRun = false;

        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "-f":
                    if (i + 1 >= args.Length)
                    {
                        Console.Error.WriteLine("Error: -f requires a value.");
                        return 1;
                    }
                    fileName = args[++i];
                    break;

                case "-d":
                    if (i + 1 >= args.Length)
                    {
                        Console.Error.WriteLine("Error: -d requires a value.");
                        return 1;
                    }
                    base64Data = args[++i];
                    break;

                case "-p":
                    if (i + 1 >= args.Length)
                    {
                        Console.Error.WriteLine("Error: -p requires a value.");
                        return 1;
                    }
                    chunkData = args[++i];
                    break;

                case "-c":
                    commit = true;
                    break;

                case "-r":
                    reset = true;
                    break;

                case "-x":
                    delete = true;
                    break;

                case "-b":
                    makeBackup = true;
                    break;

                case "-n":
                    dryRun = true;
                    break;

                default:
                    Console.Error.WriteLine($"Error: unknown parameter '{args[i]}'.");
                    PrintUsage();
                    return 1;
            }
        }

        int modeCount = (base64Data is null ? 0 : 1)
                      + (chunkData is null ? 0 : 1)
                      + (commit ? 1 : 0)
                      + (reset ? 1 : 0)
                      + (delete ? 1 : 0);

        if (fileName is null || string.IsNullOrWhiteSpace(fileName) || modeCount != 1)
        {
            PrintUsage();
            return 1;
        }

        // Dry-run has no meaning for staging and reset.
        if (dryRun && (chunkData is not null || reset))
        {
            Console.Error.WriteLine("Error: -n is only valid with -d, -c and -x.");
            return 1;
        }

        try
        {
            return Run(fileName, base64Data, chunkData, commit, makeBackup, reset, delete, dryRun);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return 1;
        }
    }

    private static void PrintUsage()
    {
        Console.Error.WriteLine("Usage:");
        Console.Error.WriteLine("  fs -f <filename> -d <base64-data> [-b] [-n]   write file in one shot");
        Console.Error.WriteLine("  fs -f <filename> -p <base64-chunk>            append chunk to staging file");
        Console.Error.WriteLine("  fs -f <filename> -c [-b] [-n]                 commit staging file to target");
        Console.Error.WriteLine("  -b                                            optional Gandalf backup (with -d, -c, -x)");
        Console.Error.WriteLine("  -n                                            dry-run: report without acting (with -d, -c, -x)");
        Console.Error.WriteLine("  fs -f <filename> -r                           reset (remove) staging file");
        Console.Error.WriteLine("  fs -f <filename> -x [-n]                   delete file (moves to the recycle bin)");
    }

    private static int Run(string fileName, string? base64Data, string? chunkData, bool commit,
                           bool makeBackup, bool reset, bool delete, bool dryRun)
    {
        // The base directory is the folder the console itself lives in.
        DirectoryInfo baseDir = new(AppContext.BaseDirectory);

        if (Path.IsPathRooted(fileName))
        {
            Console.Error.WriteLine("Error: -f must be a relative filename, not a rooted path.");
            return 1;
        }

        string fullPath = Path.GetFullPath(Path.Combine(baseDir.FullName, fileName));

        // Allow only subfolders below the executable location: reject
        // ".." escapes and sibling folders that merely share a prefix.
        string baseRoot = baseDir.FullName.TrimEnd(
            Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        if (!fullPath.StartsWith(baseRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            Console.Error.WriteLine("Error: -f may only contain subfolders below the location of the console.");
            return 1;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);

        if (base64Data is not null)
        {
            byte[] data = DecodeBase64(base64Data, "-d");

            if (dryRun)
            {
                ReportDryRun(fullPath, data.Length, makeBackup, delete: false);
                return 0;
            }

            WriteVerified(fullPath, data, makeBackup);
            Console.WriteLine($"OK: wrote {data.Length} bytes.");
            return 0;
        }

        if (delete && makeBackup)
        {
            Console.Error.WriteLine("Error: -x combined with -b is not allowed; deletes always go to the recycle bin.");
            return 1;
        }

        if (delete)
        {
            if (!File.Exists(fullPath))
            {
                Console.Error.WriteLine("Error: file to delete does not exist: " + fileName);
                return 1;
            }

            if (dryRun)
            {
                ReportDryRun(fullPath, dataLength: null, makeBackup, delete: true);
                return 0;
            }

            SendToRecycleBin(fullPath);
            Console.WriteLine("OK: file moved to the Windows recycle bin.");
            return 0;
        }

        string stagingPath = fullPath + ".part";

        if (reset)
        {
            if (File.Exists(stagingPath))
            {
                File.Delete(stagingPath);
                Console.WriteLine("Reset: staging file removed.");
            }
            else
            {
                Console.WriteLine("Reset: no staging file present.");
            }
            return 0;
        }

        if (chunkData is not null)
        {
            ValidateChunk(chunkData);
            File.AppendAllText(stagingPath, chunkData);
            long total = new FileInfo(stagingPath).Length;
            Console.WriteLine($"Staging: {total} characters buffered.");
            return 0;
        }

        // Commit mode.
        if (!File.Exists(stagingPath))
        {
            Console.Error.WriteLine("Error: no staging file found to commit. Append chunks first with -p.");
            return 1;
        }

        string staged = File.ReadAllText(stagingPath);

        byte[] payload;
        try
        {
            payload = DecodeBase64(staged, "staging file");
        }
        catch
        {
            // The staging file is left untouched so the caller can
            // inspect it; -r empties it for a fresh start.
            Console.Error.WriteLine("Hint: the staging file is intact; use -r to reset it and start over.");
            throw;
        }

        if (dryRun)
        {
            ReportDryRun(fullPath, payload.Length, makeBackup, delete: false);
            return 0;
        }

        WriteVerified(fullPath, payload, makeBackup);
        File.Delete(stagingPath);
        Console.WriteLine($"OK: wrote {payload.Length} bytes (staging removed).");
        return 0;
    }

    /// <summary>Reports what an action would do without performing it.</summary>
    private static void ReportDryRun(string fullPath, long? dataLength, bool makeBackup, bool delete)
    {
        Console.WriteLine($"Dry-run: target {fullPath}");

        if (delete)
        {
            Console.WriteLine("Dry-run: the file would be moved to the Windows recycle bin.");
        }


        else if (dataLength is long length)
        {
            string backupNote = new FileInfo(fullPath).Exists && makeBackup
                ? " (previous version would be backed up in the backup subfolder first)"
                : "";
            Console.WriteLine($"Dry-run: {length} bytes would be written{backupNote}.");
        }
    }

    private const uint FO_DELETE = 3;
    private const uint FOF_ALLOWUNDO = 0x40;
    private const uint FOF_NOCONFIRMATION = 0x10;
    private const uint FOF_SILENT = 0x4;

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private struct SHFILEOPSTRUCTW
    {
        public IntPtr hwnd;
        public uint wFunc;
        public string pFrom;
        public string pTo;
        public ushort fFlags;
        public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string lpszProgressTitle;
    }

    [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int SHFileOperationW(ref SHFILEOPSTRUCTW op);

    private static void SendToRecycleBin(string fullPath)
    {
        SHFILEOPSTRUCTW op = default;
        op.hwnd = IntPtr.Zero;
        op.wFunc = FO_DELETE;

        // SHFileOperation expects a double NUL-terminated path. Build the
        // terminator with (char)0 casts so no literal NUL ever appears in
        // the source (literal NULs break JSON serialization on push).
        op.pFrom = fullPath + (char)0 + (char)0;

        op.fFlags = (ushort)(FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT);
        int result = SHFileOperationW(ref op);
        if (result != 0)
        {
            throw new InvalidOperationException("recycle bin move failed with code " + result);
        }
    }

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
            MakeBackup(targetFile);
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
            FileInfo oldest = backups[backups.Count-1];
            SendToRecycleBin(oldest.FullName);
            Console.WriteLine($"Backup cleanup: recycled {oldest.Name}.");
            backups.RemoveAt(backups.Count-1);
        }

        Console.WriteLine($"Backup cleanup: {backups.Count} backup(s) kept for {targetFile.Name}.");
    }
}
