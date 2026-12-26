using Filesystem;
using Xunit;

namespace Filesystem.Tests;

/// <summary>
/// Unit tests for the core logic of fs.exe. Pure logic tests run without
/// touching the disk; file-writing tests use a temporary directory per test.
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

        SafeFileWriter.WriteVerified(target, data, makeBackup: false);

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

        SafeFileWriter.WriteVerified(target, data, makeBackup: false);

        Assert.Equal(data, File.ReadAllBytes(target));
    }

    [Fact]
    public void WriteVerified_LeavesNoTempFileBehind()
    {
        string target = Path.Combine(_testDir, "notemp.txt");

        SafeFileWriter.WriteVerified(target, "data"u8.ToArray(), makeBackup: false);

        Assert.False(File.Exists(target + ".tmp"));
    }

    [Fact]
    public void WriteVerified_BackupRequested_MakesBackupOfPreviousVersion()
    {
        string target = Path.Combine(_testDir, "backed.txt");
        File.WriteAllBytes(target, "v1"u8.ToArray());

        SafeFileWriter.WriteVerified(target, "v2"u8.ToArray(), makeBackup: true);

        string backupDir = Path.Combine(_testDir, "backup");
        Assert.True(Directory.Exists(backupDir));
        var backups = Directory.GetFiles(backupDir, "backed_*");
        Assert.Single(backups);

        // The backup must contain the PREVIOUS version, not the new one.
        Assert.Equal("v1"u8.ToArray(), File.ReadAllBytes(backups[0]));
    }

    [Fact]
    public void WriteVerified_NoBackupFlag_NoBackupMade()
    {
        string target = Path.Combine(_testDir, "nobackup.txt");
        File.WriteAllBytes(target, "v1"u8.ToArray());

        SafeFileWriter.WriteVerified(target, "v2"u8.ToArray(), makeBackup: false);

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
}
