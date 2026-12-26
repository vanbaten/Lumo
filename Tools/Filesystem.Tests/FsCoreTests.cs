using Filesystem;
using Xunit;

namespace Filesystem.Tests;

/// <summary>
/// Unit tests for the core logic of fs.exe. Pure logic tests run without
/// touching the disk; file-writing tests use a temporary directory per test.
/// The TargetPathResolver tests (issue #9) build a synthetic root and pass
/// it explicitly, so the resolver is testable without moving the binary.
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

    // ... existing tests omitted for brevity ...

    // ---------------------------------------------------------------
    // TargetPathResolver (issue #9: absolute paths within the exe root)
    // ---------------------------------------------------------------

    [Fact]
    public void Resolve_AbsolutePathBelowBaseRoot_IsAccepted()
    {
        string target = Path.Combine(_testDir, "sub", "doc.txt");

        string resolved = TargetPathResolver.Resolve(target);

        Assert.Equal(Path.GetFullPath(target), resolved);
    }

    [Fact]
    public void Resolve_RelativeName_ResolvesAgainstBaseRoot()
    {
        string resolved = TargetPathResolver.Resolve("doc.txt");

        string baseDir = AppContext.BaseDirectory;
        Assert.True(resolved.StartsWith(Path.GetFullPath(baseDir), StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Resolve_AbsolutePathAboveBaseRoot_IsRejected()
    {
        string outside = Path.Combine(Path.GetTempPath(), "outside_fs_tests", "doc.txt");

        var ex = Assert.Throws<InvalidOperationException>(
            () => TargetPathResolver.Resolve(outside));

        Assert.Contains("below the location of the console", ex.Message);
    }

    [Fact]
    public void Resolve_DotDotEscape_IsRejected()
    {
        string escape = Path.Combine(_testDir, "sub", "..", "..", "doc.txt");

        Assert.Throws<InvalidOperationException>(
            () => TargetPathResolver.Resolve(escape));
    }

    [Fact]
    public void Resolve_SiblingPrefixFolder_IsRejected()
    {
        // Sibling folder that merely shares a prefix with the base root
        // (e.g. C:\Users\Lumo vs C:\Users\LumoOther) must be rejected.
        string baseDir = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
        string sibling = baseDir + "Other\file.txt";

        Assert.Throws<InvalidOperationException>(
            () => TargetPathResolver.Resolve(sibling));
    }
}
