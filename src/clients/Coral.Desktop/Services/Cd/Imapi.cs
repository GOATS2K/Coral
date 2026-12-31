using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Runtime.Versioning;

namespace Coral.Desktop.Services.Cd;

/// <summary>
/// The parts of Windows' disc burning (IMAPI 2, imapi2.h) that Coral calls. Names, interface ids and call ids are from
/// that header.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class Imapi
{
    /// <summary>IMAPI_CD_SECTOR_AUDIO.</summary>
    public const int AudioSector = 0;
    /// <summary>IMAPI_FORMAT2_RAW_CD_SUBCODE_IS_RAW: each sector is its audio and 96 bytes of subcode.</summary>
    public const int RawSubcode = 3;

    public static T Create<T>(string program) =>
        (T)Activator.CreateInstance(Type.GetTypeFromProgID(program, throwOnError: true)!)!;

    [ComImport, Guid("27354130-7F64-5B0F-8F00-5D77AFBE261E"), InterfaceType(ComInterfaceType.InterfaceIsIDispatch)]
    public interface IDiscMaster2
    {
        [DispId(0)] string this[int index] { get; }
        [DispId(1)] int Count { get; }
    }

    [ComImport, Guid("27354133-7F64-5B0F-8F00-5D77AFBE261E"), InterfaceType(ComInterfaceType.InterfaceIsIDispatch)]
    public interface IDiscRecorder2
    {
        [DispId(0x100)] void EjectMedia();
        [DispId(0x106)] void InitializeDiscRecorder(string recorderUniqueId);
        [DispId(0x201)] string VendorId { get; }
        [DispId(0x202)] string ProductId { get; }
        [DispId(0x205)] object[] VolumePathNames { get; }
    }

    /// <summary>With the members of IDiscFormat2 it inherits.</summary>
    [ComImport, Guid("27354155-8F64-5B0F-8F00-5D77AFBE261E"), InterfaceType(ComInterfaceType.InterfaceIsIDispatch)]
    public interface IDiscFormat2RawCD
    {
        [DispId(0x801)] bool IsCurrentMediaSupported(IDiscRecorder2 recorder);
        [DispId(0x701)] bool MediaHeuristicallyBlank { get; }
        [DispId(0x100)] IDiscRecorder2 Recorder { set; }
        [DispId(0x104)] int LastPossibleStartOfLeadout { get; }
        [DispId(0x109)] int RequestedSectorType { get; set; }
        [DispId(0x10A)] string ClientName { set; }
        [DispId(0x10F)] object[] SupportedWriteSpeeds { get; }
        [DispId(0x200)] void PrepareMedia();
        [DispId(0x201)] void WriteMedia(IStream data);
        [DispId(0x204)] void ReleaseMedia();
        [DispId(0x205)] void SetWriteSpeed(int requestedSectorsPerSecond, bool rotationTypeIsPureCav);
    }

    /// <summary>For the length of a blank disc: IDiscFormat2RawCD tells it only while it holds the drive for a burn.</summary>
    [ComImport, Guid("27354153-9F64-5B0F-8F00-5D77AFBE261E"), InterfaceType(ComInterfaceType.InterfaceIsIDispatch)]
    public interface IDiscFormat2Data
    {
        [DispId(0x100)] IDiscRecorder2 Recorder { set; }
        [DispId(0x108)] int TotalSectorsOnMedia { get; }
    }

    [ComImport, Guid("25983550-9D65-49CE-B335-40630D901227"), InterfaceType(ComInterfaceType.InterfaceIsIDispatch)]
    public interface IRawCDImageCreator
    {
        [DispId(0x100)] int ResultingImageType { set; }
        [DispId(0x103)] bool DisableGaplessAudio { set; }
        [DispId(0x200)] IStream CreateResultImage();
        [DispId(0x201)] int AddTrack(int dataType, IStream data);
    }

    /// <summary>A file as the stream Windows reads.</summary>
    /// <param name="read">Told how many bytes Windows has read, on its thread.</param>
    public sealed class FileAsStream(FileStream file, Action<long>? read = null) : IStream
    {
        public void Read(byte[] pv, int cb, IntPtr pcbRead)
        {
            var got = file.ReadAtLeast(pv.AsSpan(0, cb), cb, throwOnEndOfStream: false);
            if (pcbRead != IntPtr.Zero) Marshal.WriteInt32(pcbRead, got);
            read?.Invoke(file.Position);
        }

        public void Seek(long dlibMove, int dwOrigin, IntPtr plibNewPosition)
        {
            var at = file.Seek(dlibMove, (SeekOrigin)dwOrigin);
            if (plibNewPosition != IntPtr.Zero) Marshal.WriteInt64(plibNewPosition, at);
        }

        // STGTY_STREAM
        public void Stat(out STATSTG pstatstg, int grfStatFlag) => pstatstg = new STATSTG { type = 2, cbSize = file.Length };

        // Windows only reads
        public void Write(byte[] pv, int cb, IntPtr pcbWritten) => throw new NotSupportedException();
        public void SetSize(long libNewSize) => throw new NotSupportedException();
        public void CopyTo(IStream pstm, long cb, IntPtr pcbRead, IntPtr pcbWritten) => throw new NotSupportedException();
        public void Commit(int grfCommitFlags) { }
        public void Revert() => throw new NotSupportedException();
        public void LockRegion(long libOffset, long cb, int dwLockType) => throw new NotSupportedException();
        public void UnlockRegion(long libOffset, long cb, int dwLockType) => throw new NotSupportedException();
        public void Clone(out IStream ppstm) => throw new NotSupportedException();
    }
}
