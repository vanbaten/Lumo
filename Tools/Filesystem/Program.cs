namespace Filesystem;

/// <summary>
/// Console tool for writing base64-encoded data to files.
///
/// Usage:
///   fs -f <filename> -d <base64-data>
///       Write the decoded base64-data to the file in one shot.
///
///   fs -f <filename> -p <base64-chunk>
///       Append a base64 chunk to the staging file <filename>.part.
///       Needed when the data does not fit on one command line
///       (cmd limit ~8191 characters). Each chunk must be a multiple
///       of 4 characters; all chunks together must form exactly one
///       valid base64 string.
///
///   fs -f <filename> -c [-b]
///       Commit:
///
///   fs -f <filename> -r
///       Reset: remove the staging file so you can start over.
///
///   fs -f <filename> -x [-b]
///       Delete: remove the file. Without -b it goes to the Windows
///       recycle bin; with -b a Gandalf backup is made first and the
///       file is deleted permanently.
///       Commit: decode the staging file, write the result to the
///       target file (with the Gandalf backup cycle) and remove the
///       staging file.
///
/// -f : filename, optionally with subfolders relative to the location
///      of the executable. Subfolders above the executable location
///      are rejected for security reasons.
///
/// With -b the tool follows the Gandalf backup strategy:
///   1. Older versions of a file are kept in a subfolder named "backup"
///      next to the file being written.
///   2. A backup is a copy of the previous version, made BEFORE the
///      original is overwritten.
///   3. Each backup gets the name of the original with a timestamp
///      postfix yyyy-MM-dd_HHmm placed before the file extension.
///   4. At most 3 older versions are kept per file; the oldest one is
///      removed as soon as a new backup is added.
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

        try
        {
            return Run(fileName, base64Data, chunkData, commit, makeBackup, reset, delete);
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
        Console.Error.WriteLine("  fs -f <filename> -d <base64-data>    write file in one shot");
        Console.Error.WriteLine("  fs -f <filename> -p <base64-chunk>   append chunk to staging file");
        Console.Error.WriteLine("  fs -f <filename> -c                  commit staging file to target");
        Console.Error.WriteLine("  -b                                    optional Gandalf backup");
        Console.Error.WriteLine("  fs -f <filename> -r                  reset (remove) staging file");
        Console.Error.WriteLine("  fs -f <filename> -x [-b]              delete file (recycle bin; with -b backup first)");
    }

    private static int Run(string fileName, string? base64Data, string? chunkData, bool commit, bool makeBackup, bool reset, bool delete)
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
            WriteVerified(fullPath, data, makeBackup);
            Console.WriteLine($"OK: wrote {data.Length} bytes.");
            return 0;
        }

        if (delete)
        {
            if (!File.Exists(fullPath))
            {
                Console.Error.WriteLine("Error: file to delete does not exist: " + fileName);
                return 1;
            }

            if (makeBackup)
            {
                MakeBackup(new FileInfo(fullPath));
                File.Delete(fullPath);
                Console.WriteLine("OK: backup made and file deleted permanently.");
            }
            else
            {
                SendToRecycleBin(fullPath);
                Console.WriteLine("OK: file moved to the Windows recycle bin.");
            }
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
        byte[] payload = DecodeBase64(staged, "staging file");

        WriteVerified(fullPath, payload, makeBackup);
        File.Delete(stagingPath);
        Console.WriteLine($"OK: wrote {payload.Length} bytes (staging removed).");
        return 0;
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
        op.pFrom = fullPath + "\0" + "\0";
        op.fFlags = (ushort)(FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT);
        int result = SHFileOperationW(ref op);
        if (result != 0)
        {
            throw new InvalidOperationException("recycle bin move failed with code " + result);
        }
    }

    /// <summary>Decodes base64 text, reporting which input was invalid.</summary>
    private static byte[] DecodeBase64(string text, string sourceLabel)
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
    private static void ValidateChunk(string chunk)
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

    /// <summary>Writes the payload with the Gandalf backup cycle and verifies the size.</summary>
    private static void WriteVerified(string fullPath, byte[] data, bool makeBackup)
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

        File.WriteAllBytes(fullPath, data);

        // Verification: refuse silent data loss. The file on disk must
        // be exactly as many bytes as we decoded.
        FileInfo written = new(fullPath);
        if (written.Length != data.Length)
        {
            throw new InvalidOperationException(
                $"verification failed, wrote {written.Length} bytes but expected {data.Length}.");
        }
    }

    /// <summary>
    /// Copies the current version of the file to the backup folder with a
    /// timestamp postfix, keeps at most MaxBackups versions and removes
    /// the oldest backup when the limit is exceeded.
    /// </summary>
    private static void MakeBackup(FileInfo targetFile)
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
        List<FileInfo> backups = backupDir
            .EnumerateFiles($"{nameWithoutExt}_*{ext}")
            .OrderBy(f => f.LastWriteTime)
            .ToList();

        while (backups.Count > MaxBackups)
        {
            FileInfo oldest = backups[0];
            oldest.Delete();
            backups.RemoveAt(0);
        }
    }
}
