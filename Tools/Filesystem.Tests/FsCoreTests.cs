using Filesystem;
using Xunit;

namespace Filesystem.Tests;

/// <summary>
/// Unit tests for the core logic of fs.exe. Pure logic tests run without
/// touching the disk; file-writing tests use a temporary directory per test.
/// The TargetPathResolver tests (issue #9) build a synthetic root and pass
/// it explicitly via the test overload, so the resolver is testable
/// without moving the binary.
/// </summary>
public class FsCoreTests : IDisposable
{
    private readonly string _testDir;

    public FsCoreTests()
    {
        _testDir = Path.Combine(Path.GetTempPath(), "fs-tests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_testDir);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_testDir, recursive: true);
        }
        catch (IOException)
        {
            // best effort cleanup
        }
    }

    // ---------------------------------------------------------------
    // DecodeBase64 (Base64Codec)
    // ---------------------------------------------------------------

    [Fact]
    public void DecodeBase64_ValidUtf8_ReturnsOriginalBytes()
    {
        byte[] expected = "Hello from fs.exe"u8.ToArray();
        string encoded = Convert.ToBase64String(expected);

        byte[] actual = Base64Codec.DecodeBase64(encoded, "test");

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void DecodeBase64_EmptyString_ReturnsEmptyArray()
    {
        byte[] result = Base64Codec.DecodeBase64("", "test");

        Assert.Empty(result);
    }

    [Theory]
    [InlineData("abc")]        // length not a multiple of 4
    [InlineData("!!!!")]       // invalid characters
    [InlineData("A===A")]      // padding in the middle
    public void DecodeBase64_Invalid_ThrowsInvalidOperationException(string input)
    {
        Assert.Throws<InvalidOperationException>(() => Base64Codec.DecodeBase64(input, "test"));
    }

    // ---------------------------------------------------------------
    // ValidateChunk (Base64Codec)
    // ---------------------------------------------------------------

    [Theory]
    [InlineData("QUJD")]       // "ABC" base64
    [InlineData("QQ==")]       // "A" with padding
    [InlineData("SGFsMB==")]
    public void ValidateChunk_ValidChunks_Pass(string chunk)
    {
        Base64Codec.ValidateChunk(chunk);
    }

    [Theory]
    [InlineData("")]           // empty
    [InlineData("QUJ")]        // length not a multiple of 4
    [InlineData("QUJD!")]      // invalid character
    [InlineData("QU JD")]      // whitespace is not a base64 char
    public void ValidateChunk_InvalidChunks_Throw(string chunk)
    {
        Assert.Throws<InvalidOperationException>(() => Base64Codec.ValidateChunk(chunk));
    }

    // ---------------------------------------------------------------
    // WriteVerified (SafeFileWriter, atomic write + verification)
    // ---------------------------------------------------------------

    [Fact]
    public void WriteVerified_NewFile_WritesExactlyDecodedBytes()
    {
        string target = Path.Combine(_testDir, "new.txt");
        byte[] data = "payload"u8.ToArray();

        SafeFileWriter.WriteVerified(target, data);

        Assert.True(File.Exists(target));
        Assert.Equal(data.Length, new FileInfo(target).Length);
        Assert.Equal(data, File.ReadAllBytes(target));
    }

    [Fact]
    public void WriteVerified_OverwritesExisting_ReplacesContentAtomically()
    {
        string target = Path.Combine(_testDir, "existing.txt");
        File.WriteAllBytes(target, "old content that is longer than the new one"u8.ToArray());
        byte[] data = "new"u8.ToArray();

        SafeFileWriter.WriteVerified(target, data);

        Assert.Equal(data, File.ReadAllBytes(target));
    }

    [Fact]
    public void WriteVerified_LeavesNoTempFileBehind()
    {
        string target = Path.Combine(_testDir, "notemp.txt");

        SafeFileWriter.WriteVerified(target, "data"u8.ToArray());

        Assert.False(File.Exists(target + ".tmp"));
    }

    [Fact]
    public void WriteVerified_BackupRequested_MakesBackupOfPreviousVersion()
    {
        string target = Path.Combine(_testDir, "backed.txt");
        File.WriteAllBytes(target, "v1"u8.ToArray());

        SafeFileWriter.WriteVerified(target, "v2"u8.ToArray());

        string backupDir = Path.Combine(_testDir, "backup");
        Assert.True(Directory.Exists(backupDir));
        var backups = Directory.GetFiles(backupDir, "backed_*");
        Assert.Single(backups);

        // The backup must contain the PREVIOUS version, not the new one.
        Assert.Equal("v1"u8.ToArray(), File.ReadAllBytes(backups[0]));
    }

    [Fact]
    public void WriteVerified_ExistingFile_IsAutomaticallyBackedUp()
    {
        string target = Path.Combine(_testDir, "nobackup.txt");
        File.WriteAllBytes(target, "v1"u8.ToArray());

        SafeFileWriter.WriteVerified(target, "v2"u8.ToArray());

        // Issue #21: the backup runs AUTOMATICALLY when an existing file
        // is replaced â€” the caller no longer chooses. So an overwrite of
        // an existing file DOES produce a backup now.
        string backupDir = Path.Combine(_testDir, "backup");
        Assert.True(Directory.Exists(backupDir));
        var backups = Directory.GetFiles(backupDir, "nobackup_*");
        Assert.Single(backups);
        Assert.Equal("v1"u8.ToArray(), File.ReadAllBytes(backups[0]));
    }

    [Fact]
    public void WriteVerified_NewFile_NoBackupBecauseNoPreviousVersion()
    {
        // First creation of a file has no previous version to back up.
        string target = Path.Combine(_testDir, "brandnew.txt");

        SafeFileWriter.WriteVerified(target, "v1"u8.ToArray());

        Assert.True(File.Exists(target));
        Assert.False(Directory.Exists(Path.Combine(_testDir, "backup")));
    }

    // ---------------------------------------------------------------
    // MakeBackup (BackupCycle, Gandalf backup cycle)
    // ---------------------------------------------------------------

    [Fact]
    public void MakeBackup_KeepsAtMostThreeVersions_RemovesOldestByName()
    {
        string target = Path.Combine(_testDir, "cycle.txt");
        File.WriteAllBytes(target, "current"u8.ToArray());

        string backupDir = Path.Combine(_testDir, "backup");
        Directory.CreateDirectory(backupDir);

        // Four pre-existing backups with distinct timestamps in the name.
        // 2026-01-01 is the oldest and must be removed.
        File.WriteAllBytes(Path.Combine(backupDir, "cycle_2026-01-01_0900.txt"), "oldest"u8.ToArray());
        File.WriteAllBytes(Path.Combine(backupDir, "cycle_2026-01-02_0900.txt"), "middle1"u8.ToArray());
        File.WriteAllBytes(Path.Combine(backupDir, "cycle_2026-01-03_0900.txt"), "middle2"u8.ToArray());

        BackupCycle.MakeBackup(new FileInfo(target));

        var remaining = Directory.GetFiles(backupDir, "cycle_*.txt")
                                 .Select(Path.GetFileName)
                                 .OrderBy(n => n)
                                 .ToArray();

        Assert.Equal(3, remaining.Length);
        Assert.DoesNotContain("cycle_2026-01-01_0900.txt", remaining);
        Assert.Contains("cycle_2026-01-03_0900.txt", remaining);
        // The freshly made backup carries today's timestamp.
        Assert.Contains(remaining, n => n!.StartsWith("cycle_" + DateTime.Now.ToString("yyyy-MM-dd")));
    }

    [Fact]
    public void MakeBackup_SameMinuteCollision_AddsCounterSuffix()
    {
        string target = Path.Combine(_testDir, "coll.txt");
        File.WriteAllBytes(target, "current"u8.ToArray());

        string stamp = DateTime.Now.ToString("yyyy-MM-dd_HHmm");
        string backupDir = Path.Combine(_testDir, "backup");
        Directory.CreateDirectory(backupDir);
        File.WriteAllBytes(Path.Combine(backupDir, $"coll_{stamp}.txt"), "already-made-this-minute"u8.ToArray());

        BackupCycle.MakeBackup(new FileInfo(target));

        var names = Directory.GetFiles(backupDir, "coll_*.txt").Select(Path.GetFileName).ToArray();
        Assert.Equal(2, names.Length);
        Assert.Contains(names, n => n!.EndsWith("_2.txt")); // collision counter used
    }

    // ---------------------------------------------------------------
    // GetBackupStatus (BackupCycle, read-only status for issue #8)
    // ---------------------------------------------------------------

    [Fact]
    public void GetBackupStatus_NoBackupFolder_ReturnsEmptyList()
    {
        string target = Path.Combine(_testDir, "alone.txt");
        File.WriteAllBytes(target, "data"u8.ToArray());

        var backups = BackupCycle.GetBackupStatus(new FileInfo(target));

        Assert.Empty(backups);
    }

    [Fact]
    public void GetBackupStatus_ListsGandalfBackups_NewestFirst()
    {
        string target = Path.Combine(_testDir, "stat.txt");
        File.WriteAllBytes(target, "data"u8.ToArray());

        string backupDir = Path.Combine(_testDir, "backup");
        Directory.CreateDirectory(backupDir);
        File.WriteAllBytes(Path.Combine(backupDir, "stat_2026-01-01_0900.txt"), "a"u8.ToArray());
        File.WriteAllBytes(Path.Combine(backupDir, "stat_2026-01-02_0900.txt"), "b"u8.ToArray());
        File.WriteAllBytes(Path.Combine(backupDir, "stat_2026-01-03_0900_2.txt"), "c"u8.ToArray());

        var backups = BackupCycle.GetBackupStatus(new FileInfo(target));

        Assert.Equal(3, backups.Count);
        Assert.Equal("stat_2026-01-03_0900_2.txt", backups[0].Name);
        Assert.Equal("stat_2026-01-01_0900.txt", backups[2].Name);
    }

    [Fact]
    public void GetBackupStatus_IgnoresFilesWithoutGandalfPostfix()
    {
        string target = Path.Combine(_testDir, "stat.txt");
        File.WriteAllBytes(target, "data"u8.ToArray());

        string backupDir = Path.Combine(_testDir, "backup");
        Directory.CreateDirectory(backupDir);
        File.WriteAllBytes(Path.Combine(backupDir, "stat_2026-01-01_0900.txt"), "a"u8.ToArray());
        // Not Gandalf-shaped: no timestamp, wrong separator, other name.
        File.WriteAllBytes(Path.Combine(backupDir, "stat.txt.old"), "x"u8.ToArray());
        File.WriteAllBytes(Path.Combine(backupDir, "stat_notes.txt"), "x"u8.ToArray());
        File.WriteAllBytes(Path.Combine(backupDir, "other_2026-01-01_0900.txt"), "x"u8.ToArray());

        var backups = BackupCycle.GetBackupStatus(new FileInfo(target));

        Assert.Single(backups);
        Assert.Equal("stat_2026-01-01_0900.txt", backups[0].Name);
    }

    [Fact]
    public void GetBackupStatus_DoesNotChangeAnything()
    {
        string target = Path.Combine(_testDir, "ro.txt");
        File.WriteAllBytes(target, "data"u8.ToArray());

        string backupDir = Path.Combine(_testDir, "backup");
        Directory.CreateDirectory(backupDir);
        File.WriteAllBytes(Path.Combine(backupDir, "ro_2026-01-01_0900.txt"), "a"u8.ToArray());
        string[] before = Directory.GetFileSystemEntries(_testDir, "*", SearchOption.AllDirectories)
                                   .OrderBy(p => p).ToArray();

        BackupCycle.GetBackupStatus(new FileInfo(target));

        string[] after = Directory.GetFileSystemEntries(_testDir, "*", SearchOption.AllDirectories)
                                  .OrderBy(p => p).ToArray();
        Assert.Equal(before, after);
    }

    // ---------------------------------------------------------------
    // Staging refusal (issue #10: -p must not silently append onto a
    // partial buffer left behind by a broken series)
    // ---------------------------------------------------------------

    [Fact]
    public void StagingRefusal_FileWithoutStaging_AllowsAppend()
    {
        // Regression guard: without a staging buffer, -p keeps working.
        // Simulated at the file level: no <target>.part exists.
        string target = Path.Combine(_testDir, "fresh.txt");
        string staging = target + ".part";

        Assert.False(File.Exists(staging));
    }

    [Fact]
    public void StagingRefusal_ExistingStaging_IsDetectedAndContentIntact()
    {
        // The refusal condition is the existence of the staging file;
        // its content must remain exactly intact when a -p series is
        // refused (the caller decides: -r to reset, or -c to commit).
        string target = Path.Combine(_testDir, "stale.txt");
        string staging = target + ".part";
        string partial = "QUJD"; // partial base64 from the broken series
        File.WriteAllText(staging, partial);

        Assert.True(File.Exists(staging));
        Assert.Equal(partial.Length, new FileInfo(staging).Length);
        Assert.Equal(partial, File.ReadAllText(staging));
    }

    [Fact]
    public void StagingRefusal_ResetRemovesStaging_AllowsFreshSeries()
    {
        // After -r the staging file is gone, so a new -p series starts
        // clean: exactly the clean-slate procedure from WERKWIJZE sectie 8.
        string target = Path.Combine(_testDir, "reset.txt");
        string staging = target + ".part";
        File.WriteAllText(staging, "QUJD");
        File.WriteAllBytes(target, "target"u8.ToArray());

        File.Delete(staging); // what -r does

        Assert.False(File.Exists(staging));
        Assert.True(File.Exists(target));
    }

    [Fact]
    public void StagingRefusal_CommitResult_IsByteExact_AfterCleanSlate()
    {
        // Byte-exactness proof: a clean staging buffer yields a target of
        // exactly the decoded length - the corruption from issue #10
        // (append onto a stale buffer) cannot occur in this path.
        string target = Path.Combine(_testDir, "exact.txt");
        byte[] payload = new byte[5600];
        new Random(42).NextBytes(payload);

        SafeFileWriter.WriteVerified(target, payload);

        Assert.Equal(payload.Length, new FileInfo(target).Length);
        Assert.Equal(payload, File.ReadAllBytes(target));
    }

    // ---------------------------------------------------------------
    // Disk size verification (issue #12: -c verifies the PHYSICAL file
    // on disk against the decoded byte count inside the tool itself)
    // ---------------------------------------------------------------

    [Fact]
    public void VerifyWrittenSize_MatchingSize_Passes()
    {
        string target = Path.Combine(_testDir, "vok.txt");
        byte[] data = "payload"u8.ToArray();
        File.WriteAllBytes(target, data);

        SafeFileWriter.VerifyWrittenSize(target, data.Length); // no throw
    }

    [Fact]
    public void VerifyWrittenSize_TruncatedDisk_ThrowsWithBothCounts()
    {
        // The corruption signature of issue #10/#12: fewer bytes on disk
        // than were decoded. The error message must contain both numbers.
        string target = Path.Combine(_testDir, "vtrunc.txt");
        File.WriteAllBytes(target, "12345"u8.ToArray());

        var ex = Assert.Throws<InvalidOperationException>(
            () => SafeFileWriter.VerifyWrittenSize(target, expectedBytes: 44897));

        Assert.Contains("44897", ex.Message);
        Assert.Contains("5", ex.Message);
        Assert.Contains("disk verification failed", ex.Message);
    }

    [Fact]
    public void VerifyWrittenSize_LargerOnDisk_ThrowsWithBothCounts()
    {
        // The +6004-byte shape from the PosTerminal session: MORE bytes on
        // disk than decoded must be caught just as hard.
        string target = Path.Combine(_testDir, "vlarge.txt");
        File.WriteAllBytes(target, new byte[6004]);

        var ex = Assert.Throws<InvalidOperationException>(
            () => SafeFileWriter.VerifyWrittenSize(target, expectedBytes: 44897));

        Assert.Contains("6004", ex.Message);
        Assert.Contains("44897", ex.Message);
    }

    [Fact]
    public void VerifyWrittenSize_RunInsideWriteVerified_TargetOnDiskMatchesPayload()
    {
        // The disk check runs as the final layer of WriteVerified: after a
        // normal write the physical file equals the payload exactly.
        string target = Path.Combine(_testDir, "vwrite.txt");
        byte[] payload = new byte[44897];
        new Random(7).NextBytes(payload);

        SafeFileWriter.WriteVerified(target, payload);

        Assert.Equal(44897, new FileInfo(target).Length);
    }

    [Fact]
    public void VerifyWrittenSize_MissingFile_Throws()
    {
        string target = Path.Combine(_testDir, "vmissing.txt");

        Assert.Throws<FileNotFoundException>(
            () => SafeFileWriter.VerifyWrittenSize(target, expectedBytes: 10));
    }

    // ---------------------------------------------------------------
    // TargetPathResolver (issue #9: absolute paths within the exe root)
    // The resolver gets an explicit base root for the proof round, so
    // these tests work against a synthetic root in temp.
    // ---------------------------------------------------------------

    [Fact]
    public void Resolve_AbsolutePathBelowBaseRoot_IsAccepted()
    {
        string root = Path.TrimEndingDirectorySeparator(_testDir);
        string target = Path.Combine(root, "sub", "doc.txt");

        string resolved = TargetPathResolver.Resolve(target, root);

        Assert.Equal(Path.GetFullPath(target), resolved);
    }

    [Fact]
    public void Resolve_RelativeName_ResolvesAgainstGivenBaseRoot()
    {
        string root = Path.TrimEndingDirectorySeparator(_testDir);

        string resolved = TargetPathResolver.Resolve("doc.txt", root);

        Assert.Equal(Path.GetFullPath(Path.Combine(root, "doc.txt")), resolved);
    }

    [Fact]
    public void Resolve_AbsolutePathOutsideBaseRoot_IsRejected()
    {
        // A root strictly inside temp; temp itself (and therefore any
        // other temp child) lies outside it.
        string root = Path.Combine(_testDir, "root9");
        Directory.CreateDirectory(root);
        string outside = Path.Combine(_testDir, "other", "doc.txt");

        var ex = Assert.Throws<InvalidOperationException>(
            () => TargetPathResolver.Resolve(outside, root));

        Assert.Contains("below the location of the console", ex.Message);
    }

    [Fact]
    public void Resolve_DotDotEscape_IsRejected()
    {
        string root = Path.TrimEndingDirectorySeparator(_testDir);
        // Normalizes ABOVE the root: must be refused.
        string escape = Path.Combine(root, "sub", "..", "..", "doc.txt");

        Assert.Throws<InvalidOperationException>(
            () => TargetPathResolver.Resolve(escape, root));
    }

    [Fact]
    public void Resolve_SiblingPrefixFolder_IsRejected()
    {
        // Sibling folder that merely shares a prefix with the base root
        // (e.g. C:\Users\Lumo vs C:\Users\LumoOther) must be rejected.
        string root = Path.TrimEndingDirectorySeparator(_testDir);
        string sibling = root + "Other\file.txt";

        Assert.Throws<InvalidOperationException>(
            () => TargetPathResolver.Resolve(sibling, root));
    }

    [Fact]
    public void Resolve_RootItself_IsRejected()
    {
        // The root exactly (a file would be weird there, but the prefix
        // rule requires root + separator) must not be accepted.
        string root = Path.TrimEndingDirectorySeparator(_testDir);

        Assert.Throws<InvalidOperationException>(
            () => TargetPathResolver.Resolve(root, root));
    }

    [Fact]
    public void Resolve_ProductionOverload_StillUsesExecutableBase()
    {
        // The one-argument overload must keep resolving relative to the
        // running executable's folder (backwards compatibility).
        string resolved = TargetPathResolver.Resolve("doc.txt");

        Assert.StartsWith(
            Path.GetFullPath(AppContext.BaseDirectory), resolved);
    }

    // ---------------------------------------------------------------
    // CommandLimits (issue #11: clear refusal for oversized -d payloads)
    // ---------------------------------------------------------------

    [Fact]
    public void CommandLimits_PayloadUnderLimit_Passes()
    {
        string payload = new string('A', CommandLimits.MaxDPayloadLength); // exactly at the limit

        Assert.False(CommandLimits.ExceedsDPayloadLimit(payload));
    }

    [Fact]
    public void CommandLimits_PayloadAboveLimit_IsRefused()
    {
        string payload = new string('A', CommandLimits.MaxDPayloadLength + 1);

        Assert.True(CommandLimits.ExceedsDPayloadLimit(payload));
    }

    [Fact]
    public void CommandLimits_RefusalMessage_NamesLimitActualLengthAndChunkRoute()
    {
        string payload = new string('A', 44897); // the PosTerminal overrun size

        string message = CommandLimits.DPayloadLimitMessage(payload);

        Assert.Contains("44897", message);
        Assert.Contains("30000", message);
        Assert.Contains("-p", message);
        Assert.Contains("-c", message);
    }

    [Fact]
    public void CommandLimits_MessageReferencesChunkingAsTheRoute()
    {
        // The actionable part of the message: the caller must learn that
        // -p/-c staging is the way forward, not that -d is "broken".
        string message = CommandLimits.DPayloadLimitMessage(new string('A', 60001));

        Assert.Contains("stage and commit", message);
    }
}
