namespace Filesystem;

/// <summary>
/// Console tool for writing base64-encoded data to files.
///
/// Usage:
///   fs -f <filename> -d <base64-data> [-b] [-n]
///       Write the decoded base64-data to the file in one shot.
///       Payloads above 30000 characters are refused with a pointer to
///       the -p/-c chunking route (issue #11); the underlying Windows
///       command line fails around 32k anyway, before fs.exe starts.
///
///   fs -f <filename> [-o] -p <base64-chunk>
///       Append a base64 chunk to the staging file <filename>.part.
///       Needed when the data does not fit on one command line
///       (cmd limit ~8191 characters). Each chunk must be a multiple
///       of 4 characters; all chunks together must form exactly one
///       valid base64 string.
///       Appending onto an existing staging buffer is REFUSED unless
///       -o is given: -o deletes the stale buffer first and starts a
///       fresh series (issue #10: silent appends onto a leftover
///       partial buffer corrupted the target). A normal multi-chunk
///       series starts with -o -p and continues with plain -p.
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
///   fs -f <filename> -s
///       Status: report the Gandalf backup situation for the file
///       (how many backups, their names) AND the current staging
///       situation (bytes buffered in <filename>.part), without
///       changing anything. Same backup output as -n -b but always
///       permitted.
///
/// -f : the target file. A RELATIVE name resolves against the folder
///      of the executable (NOT the current working directory). An
///      ABSOLUTE path is accepted when it lies below the executable's
///      own folder (issue #9); absolute paths above or outside it are
///      rejected, as are ".." escapes and sibling folders that merely
///      share a prefix. -b, -p/-c, -x and -n work unchanged with both
///      forms.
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
///      With -n -b on an EXISTING file the dry-run additionally prints
///      the current backup status (how many older versions, their
///      names) without making a backup or writing anything.
///
/// Writes are atomic: the payload is first written to a temporary
/// file <filename>.tmp and verified there, then moved into place, so
/// a crash can never leave a half-written target file.
/// </summary>
public static class Program
{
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
        bool status = false;
        bool overwriteStaging = false;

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

                case "-s":
                    status = true;
                    break;

                case "-o":
                    overwriteStaging = true;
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
                      + (delete ? 1 : 0)
                      + (status ? 1 : 0);

        if (fileName is null || string.IsNullOrWhiteSpace(fileName) || modeCount != 1)
        {
            PrintUsage();
            return 1;
        }

        // Dry-run has no meaning for staging, reset and status.
        if (dryRun && (chunkData is not null || reset || status))
        {
            Console.Error.WriteLine("Error: -n is only valid with -d, -c and -x.");
            return 1;
        }

        // -b is only valid with -d, -c and -n. Status is read-only.
        if (makeBackup && (status || reset || chunkData is not null))
        {
            Console.Error.WriteLine("Error: -b is only valid with -d, -c and -n.");
            return 1;
        }

        // -o exists only to start a fresh staging series (issue #10).
        if (overwriteStaging && chunkData is null)
        {
            Console.Error.WriteLine("Error: -o is only valid with -p (it deletes the staging buffer and starts a fresh series).");
            return 1;
        }

        // An oversized -d payload is refused with an actionable message
        // (issue #11): the Windows command line fails around 32k with an
        // opaque WinError 206 BEFORE fs.exe starts, so payloads near that
        // ceiling must not be encouraged; the -p/-c route is the answer.
        if (base64Data is not null && CommandLimits.ExceedsDPayloadLimit(base64Data))
        {
            Console.Error.WriteLine("Error: " + CommandLimits.DPayloadLimitMessage(base64Data));
            return 1;
        }

        try
        {
            return Run(fileName, base64Data, chunkData, commit, makeBackup, reset, delete, dryRun, status, overwriteStaging);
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
        Console.Error.WriteLine("  fs -f <filename> -o -p <base64-chunk>         start fresh staging series with chunk");
        Console.Error.WriteLine("  fs -f <filename> -p <base64-chunk>            append chunk to staging file");
        Console.Error.WriteLine("  fs -f <filename> -c [-b] [-n]                 commit staging file to target");
        Console.Error.WriteLine("  -b                                            optional Gandalf backup (with -d, -c, -n)");
        Console.Error.WriteLine("  -n                                            dry-run: report without acting (with -d, -c, -x)");
        Console.Error.WriteLine("  -n -b                                         dry-run with current backup status report (existing file)");
        Console.Error.WriteLine("  fs -f <filename> -s                           backup and staging status report (no action)");
        Console.Error.WriteLine("  fs -f <filename> -r                           reset (remove) staging file");
        Console.Error.WriteLine("  fs -f <filename> -x [-n]                   delete file (moves to the recycle bin)");
    }

    private static int Run(string fileName, string? base64Data, string? chunkData, bool commit,
                           bool makeBackup, bool reset, bool delete, bool dryRun, bool status,
                           bool overwriteStaging)
    {
        // Resolution and containment validation live in TargetPathResolver
        // (issue #9): relative names resolve against the exe's own folder,
        // absolute paths are taken as-is; both must stay below the exe's
        // own root. Anything outside raises, caught by Main -> exit 1.
        string fullPath = TargetPathResolver.Resolve(fileName);

        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);

        if (status)
        {
            ReportBackupStatus(fullPath);
            return 0;
        }

        if (base64Data is not null)
        {
            byte[] data = Base64Codec.DecodeBase64(base64Data, "-d");

            if (dryRun)
            {
                ReportDryRun(fullPath, data.Length, makeBackup, delete: false);
                return 0;
            }

            SafeFileWriter.WriteVerified(fullPath, data, makeBackup);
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

            RecycleBin.SendToRecycleBin(fullPath);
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
            // Refuse appending onto an existing staging buffer (issue #10):
            // a broken -p series leaves a partial buffer behind, and a
            // silent append onto it corrupts the committed target. A fresh
            // series must start EXPLICITLY with -o -p, which deletes the
            // stale buffer first; continuation chunks use plain -p.
            if (File.Exists(stagingPath))
            {
                if (overwriteStaging)
                {
                    File.Delete(stagingPath);
                    Console.WriteLine("Staging: previous buffer deleted; fresh series started.");
                }
                else
                {
                    Console.Error.WriteLine($"Error: staging buffer non-empty ({new FileInfo(stagingPath).Length} characters); refusing to append (issue #10). Start a fresh series with -o -p, continue with -p, or inspect with -s.");
                    return 1;
                }
            }

            Base64Codec.ValidateChunk(chunkData);
            File.AppendAllText(stagingPath, chunkData);
            long total = new FileInfo(stagingPath).Length;
            Console.WriteLine($"Staging: {total} characters buffered.");
            return 0;
        }

        // Commit mode.
        if (!File.Exists(stagingPath))
        {
            Console.Error.WriteLine("Error: no staging file found to commit. Append chunks first with -o -p (fresh series) or -p (continuation).");
            return 1;
        }

        string staged = File.ReadAllText(stagingPath);

        byte[] payload;
        try
        {
            payload = Base64Codec.DecodeBase64(staged, "staging file");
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

        SafeFileWriter.WriteVerified(fullPath, payload, makeBackup);
        File.Delete(stagingPath);
        Console.WriteLine($"OK: wrote {payload.Length} bytes (staging removed).");
        return 0;
    }

    /// <summary>
    /// Prints the Gandalf backup situation for a target file: whether the
    /// file exists, how many backups it has and their names, plus the
    /// current staging situation (bytes buffered in <filename>.part).
    /// Read-only; changes nothing. Shared by -s and the -n -b dry-run.
    /// </summary>
    private static void ReportBackupStatus(string fullPath)
    {
        FileInfo target = new(fullPath);
        Console.WriteLine($"Status: target {fullPath}");
        Console.WriteLine(target.Exists
            ? "Status: file exists."
            : "Status: file does not exist (no backups possible yet).");

        List<FileInfo> backups = BackupCycle.GetBackupStatus(target);
        Console.WriteLine($"Status: {backups.Count} backup(s) present.");
        foreach (FileInfo backup in backups)
        {
            Console.WriteLine($"Status: backup: {backup.Name}");
        }

        string stagingPath = fullPath + ".part";
        FileInfo staging = new(stagingPath);
        Console.WriteLine(staging.Exists
            ? $"Status: staging buffer: {staging.Length} characters in {staging.Name}."
            : "Status: no staging buffer present.");
    }

    /// <summary>
    /// Dry-run report for -d, -c and -x. With -n -b on an existing target
    /// (issue #8) the current backup status is printed too, so the
    /// administrator sees the backup situation without any action taken.
    /// </summary>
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

            if (makeBackup && new FileInfo(fullPath).Exists)
            {
                List<FileInfo> backups = BackupCycle.GetBackupStatus(new FileInfo(fullPath));
                Console.WriteLine($"Dry-run: current backup status: {backups.Count} backup(s) present.");
                foreach (FileInfo backup in backups)
                {
                    Console.WriteLine($"Dry-run: backup: {backup.Name}");
                }
            }
        }
    }
}
