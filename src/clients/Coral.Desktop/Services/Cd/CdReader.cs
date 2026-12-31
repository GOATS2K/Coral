using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace Coral.Desktop.Services.Cd;

/// <summary>Reads an audio CD: where its tracks start, and its sound. Names and layouts are from ntddcdrm.h.</summary>
[SupportedOSPlatform("windows")]
internal sealed partial class CdReader : IDisposable
{
    private const uint GENERIC_READ = 0x80000000;
    private const uint FILE_SHARE_READ_WRITE = 3;
    private const uint OPEN_EXISTING = 3;
    private const uint IOCTL_CDROM_READ_TOC_EX = 0x00024054;
    private const uint IOCTL_CDROM_RAW_READ = 0x0002403E;
    /// <summary>TRACK_MODE_TYPE's CDDA.</summary>
    private const int CDDA = 2;
    /// <summary>Windows found another disc in the drive, also a CD it has just burned. HRESULT_FROM_WIN32(ERROR_MEDIA_CHANGED), winerror.h.</summary>
    public const int MediaChanged = unchecked((int)0x80070456);
    /// <summary>One call reads at most this much.</summary>
    private const int AtOnce = 25;

    private readonly SafeFileHandle _drive;

    /// <param name="drive">"E:".</param>
    public CdReader(string drive)
    {
        _drive = CreateFile($@"\\.\{drive}", GENERIC_READ, FILE_SHARE_READ_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
        if (_drive.IsInvalid) throw Failed("open the drive");
    }

    /// <summary>Each track's first sector, then the end of the last one.</summary>
    public IReadOnlyList<int> Starts()
    {
        // CDROM_READ_TOC_EX: the table of contents, from track 1
        var toc = Call(IOCTL_CDROM_READ_TOC_EX, [0, 1, 0, 0], 804);
        var starts = new List<int>();
        for (var at = 4; at + 8 <= BinaryPrimitives.ReadUInt16BigEndian(toc) + 2; at += 8) starts.Add(BinaryPrimitives.ReadInt32BigEndian(toc.AsSpan(at + 4)));
        return starts;
    }

    public byte[] Read(int sector, int count)
    {
        var sound = new byte[count * CdAudio.Sector];
        for (var done = 0; done < count; done += AtOnce)
        {
            var now = Math.Min(AtOnce, count - done);
            // RAW_READ_INFO: the place in sectors of 2048 bytes, whatever is read
            var where = new byte[16];
            BinaryPrimitives.WriteInt64LittleEndian(where, (sector + done) * 2048L);
            BinaryPrimitives.WriteInt32LittleEndian(where.AsSpan(8), now);
            BinaryPrimitives.WriteInt32LittleEndian(where.AsSpan(12), CDDA);
            Call(IOCTL_CDROM_RAW_READ, where, now * CdAudio.Sector).CopyTo(sound, done * CdAudio.Sector);
        }
        return sound;
    }

    private byte[] Call(uint code, byte[] question, int size)
    {
        var answer = new byte[size];
        if (!DeviceIoControl(_drive, code, question, question.Length, answer, size, out _, IntPtr.Zero)) throw Failed("read the CD");
        return answer;
    }

    private static IOException Failed(string what) => new($"Couldn’t {what}: {Marshal.GetLastPInvokeErrorMessage()}", unchecked((int)0x80070000) | Marshal.GetLastPInvokeError());

    public void Dispose() => _drive.Dispose();

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeviceIoControl(SafeFileHandle device, uint code, byte[] inBuffer, int inSize, [Out] byte[] outBuffer, int outSize, out int returned, IntPtr overlapped);
}
