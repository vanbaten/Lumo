namespace Filesystem;

/// <summary>
/// Moves files to the Windows recycle bin via the shell, so every
/// deletion performed by fs.exe stays reversible.
/// </summary>
internal static class RecycleBin
{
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

    /// <summary>Moves a file to the Windows recycle bin; throws on failure.</summary>
    internal static void SendToRecycleBin(string fullPath)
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
}
