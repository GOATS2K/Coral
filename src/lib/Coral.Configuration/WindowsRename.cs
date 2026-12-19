using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Coral.Configuration;

/// <summary>
/// Replaces a file in one step on Windows, also while readers that allow delete have it open. File.Move fails with
/// "Access denied" then, and File.Replace leaves a moment without the file.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class WindowsRename
{
    private const uint Delete = 0x00010000;
    private const uint ShareAll = 0x7; // read, write, delete
    private const uint OpenExisting = 3;
    private const int FileRenameInfoEx = 22;
    private const uint ReplaceIfExists = 0x1;
    private const uint PosixSemantics = 0x2;

    public static void Replace(string source, string target)
    {
        using var handle = CreateFileW(Path.GetFullPath(source), Delete, ShareAll, 0, OpenExisting, 0, 0);
        if (handle.IsInvalid)
            throw Error(source);

        // FILE_RENAME_INFO: flags, root directory handle (none), name length in bytes, name ending in a null.
        var name = Encoding.Unicode.GetBytes(Path.GetFullPath(target));
        var lengthAt = IntPtr.Size * 2;
        var info = new byte[lengthAt + sizeof(uint) + name.Length + sizeof(char)];
        BinaryPrimitives.WriteUInt32LittleEndian(info, ReplaceIfExists | PosixSemantics);
        BinaryPrimitives.WriteInt32LittleEndian(info.AsSpan(lengthAt), name.Length);
        name.CopyTo(info, lengthAt + sizeof(uint));

        if (!SetFileInformationByHandle(handle, FileRenameInfoEx, info, (uint)info.Length))
            throw Error(target);
    }

    private static IOException Error(string path)
    {
        var error = new Win32Exception(Marshal.GetLastPInvokeError());
        return new IOException($"Could not replace '{path}': {error.Message}", error);
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, nint security,
        uint creation, uint flags, nint template);

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle file, int infoClass, byte[] info, uint size);
}
