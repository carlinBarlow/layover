using System.IO;   // WPF projects leave System.IO out of implicit usings
using System.Runtime.InteropServices;
using System.Threading;
using Layover.Core.Services;

namespace Layover.App.Interop;

/// <summary>
/// The Windows Recycle Bin through SHFileOperation. Windows itself warns before anything would be deleted
/// for good (a drive with no Recycle Bin, or a file too big for it), so a delete never silently skips it.
/// </summary>
public sealed class RecycleBin : IRecycleBin
{
    public bool HasRecycleBin(string path)
    {
        try
        {
            if (path.StartsWith(@"\\", StringComparison.Ordinal)) return false;   // network share
            return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path))!).DriveType == DriveType.Fixed;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException) { return false; }
    }

    public bool Recycle(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0) return true;

        // The shell's dialogs (progress, "delete permanently?") want an STA thread of their own
        var result = 0;
        var aborted = false;
        var thread = new Thread(() =>
        {
            var op = new SHFILEOPSTRUCT
            {
                wFunc = FO_DELETE,
                pFrom = string.Join('\0', paths.Select(Path.GetFullPath)) + "\0\0",   // double null terminated list
                fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_WANTNUKEWARNING | FOF_NOERRORUI,
            };
            result = SHFileOperation(ref op);
            aborted = op.fAnyOperationsAborted;
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (aborted) return false;
        if (result != 0)
            throw new IOException("Windows couldn't move the files to the Recycle Bin. If the title is playing or one of its files is open in another program, close it and try again.", result);
        return true;
    }

    private const uint FO_DELETE = 0x0003;
    private const ushort FOF_NOCONFIRMATION = 0x0010;
    private const ushort FOF_ALLOWUNDO = 0x0040;
    private const ushort FOF_NOERRORUI = 0x0400;
    private const ushort FOF_WANTNUKEWARNING = 0x4000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public uint wFunc;
        public string pFrom;
        public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref SHFILEOPSTRUCT lpFileOp);
}
