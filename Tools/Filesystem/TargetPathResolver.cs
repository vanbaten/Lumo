namespace Filesystem;

/// <summary>
/// Path resolution and containment validation for the -f target.
/// Both relative names (resolved against the exe's own folder) and
/// absolute paths are accepted, but every resolved target must land
/// below the exe's own root; anything else is rejected (issue #9).
/// </summary>
internal static class TargetPathResolver
{
    /// <summary>
    /// Resolves the -f value to a full path and validates it. A rooted
    /// path is taken literally; a relative name resolves against the
    /// folder of the running executable (NOT the current working
    /// directory). Both forms must stay below the exe's own root:
    /// ".." escapes and sibling folders that merely share a prefix are
    /// rejected. Returns the normalized full path of the target.
    /// The baseRoot overload exists for unit tests (issue #9 proof
    /// round); production callers use the default (exe folder).
    /// </summary>
    internal static string Resolve(string fileName)
    {
        return Resolve(fileName, AppContext.BaseDirectory);
    }

    /// <summary>Core resolution against an explicit base root.</summary>
    internal static string Resolve(string fileName, string baseDirectory)
    {
        DirectoryInfo baseDir = new(baseDirectory);
        string baseRoot = baseDir.FullName.TrimEnd(
            Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        string fullPath;
        if (Path.IsPathRooted(fileName))
        {
            // Absolute form (issue #9): normalize and use as-is.
            fullPath = Path.GetFullPath(fileName);
        }
        else
        {
            // Relative form: always resolved against the exe's own folder.
            fullPath = Path.GetFullPath(Path.Combine(baseDir.FullName, fileName));
        }

        // Allow only subfolders below the executable location: reject
        // ".." escapes and sibling folders that merely share a prefix.
        if (!fullPath.StartsWith(baseRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "-f may only address subfolders below the location of the console: " + fullPath);
        }

        return fullPath;
    }
}
