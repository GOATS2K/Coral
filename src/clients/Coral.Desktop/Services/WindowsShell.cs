using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Coral.Desktop.Services;

/// <summary>
/// Explorer's "Open file location": opens the file's folder with the file selected, through the shell's own call
/// (shlobj_core.h). The path goes in as one string, so commas, spaces and Japanese letters need no quoting, unlike
/// <c>explorer.exe /select,</c>. An Explorer window already on that folder is reused.
/// </summary>
[SupportedOSPlatform("windows")]
internal static partial class WindowsShell
{
    /// <summary>True when Explorer was asked to show the file; false when the shell can't parse the path.</summary>
    public static bool ShowSelected(string path)
    {
        var parsed = SHParseDisplayName(path, IntPtr.Zero, out var item, 0, out _);
        using (item)
        {
            if (parsed < 0 || item.IsInvalid)
            {
                Console.Error.WriteLine($"[Coral] the shell can't parse {path}: 0x{parsed:X8}");
                return false;
            }
            // No child items: the shell selects the item itself in its parent folder.
            var shown = SHOpenFolderAndSelectItems(item, 0, IntPtr.Zero, 0);
            if (shown < 0) Console.Error.WriteLine($"[Coral] the shell can't show {path}: 0x{shown:X8}");
            return shown >= 0;
        }
    }

    /// <summary>An item ID list (PIDLIST_ABSOLUTE, shtypes.h), freed with ILFree.</summary>
    private sealed class ItemIdList() : SafeHandle(IntPtr.Zero, ownsHandle: true)
    {
        public override bool IsInvalid => handle == IntPtr.Zero;

        protected override bool ReleaseHandle()
        {
            ILFree(handle);
            return true;
        }
    }

    // HRESULT SHParseDisplayName(PCWSTR pszName, IBindCtx *pbc, PIDLIST_ABSOLUTE *ppidl, SFGAOF sfgaoIn, SFGAOF *psfgaoOut)
    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHParseDisplayName(string pszName, IntPtr pbc, out ItemIdList ppidl, uint sfgaoIn, out uint psfgaoOut);

    // HRESULT SHOpenFolderAndSelectItems(PCIDLIST_ABSOLUTE pidlFolder, UINT cidl, PCUITEMID_CHILD_ARRAY apidl, DWORD dwFlags)
    [LibraryImport("shell32.dll")]
    private static partial int SHOpenFolderAndSelectItems(ItemIdList pidlFolder, uint cidl, IntPtr apidl, uint dwFlags);

    // void ILFree(PIDLIST_RELATIVE pidl)
    [LibraryImport("shell32.dll")]
    private static partial void ILFree(IntPtr pidl);
}
