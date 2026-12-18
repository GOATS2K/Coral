using System.Runtime.InteropServices;
using System.Text;

namespace Coral.Inference.GpuRuntime;

/// <summary>An NVIDIA GPU as the driver reports it.</summary>
/// <param name="DriverCudaVersion">cuDriverGetVersion: the newest CUDA the driver runs (13000 = CUDA 13.0).</param>
/// <param name="ComputeCapability">Major × 10 + minor (Turing is 75).</param>
public sealed record NvidiaDevice(string Name, int DriverCudaVersion, int ComputeCapability);

/// <summary>Asks the NVIDIA driver for its GPUs.</summary>
public interface INvidiaDriver
{
    /// <summary>The GPUs, or empty when there is no NVIDIA driver or no GPU. Never throws.</summary>
    IReadOnlyList<NvidiaDevice> Devices();
}

public enum GpuSupport
{
    /// <summary>No NVIDIA GPU Coral can use here: the option is hidden.</summary>
    None,

    /// <summary>A GPU Coral could use once the driver is updated.</summary>
    DriverTooOld,

    Usable,
}

/// <param name="Gpu">The GPU's name, for None null.</param>
public sealed record GpuDetection(GpuSupport Support, string? Gpu)
{
    public static readonly GpuDetection None = new(GpuSupport.None, null);
}

public static class NvidiaGpu
{
    /// <summary>
    /// Whether the GPU files can be used: only on a platform the pinned file has, with a Turing or newer GPU. Of
    /// several GPUs the newest one counts.
    /// </summary>
    public static GpuDetection Detect(INvidiaDriver driver, GpuRuntimePins pins, string? platform)
    {
        if (pins.For(platform) == null) return GpuDetection.None;
        var device = driver.Devices()
            .Where(d => d.ComputeCapability >= pins.MinComputeCapability)
            .OrderByDescending(d => d.ComputeCapability)
            .FirstOrDefault();
        if (device == null) return GpuDetection.None;
        return device.DriverCudaVersion >= pins.MinDriverCudaVersion
            ? new GpuDetection(GpuSupport.Usable, device.Name)
            : new GpuDetection(GpuSupport.DriverTooOld, device.Name);
    }
}

/// <summary>
/// The CUDA driver API in the driver's own library (libcuda.so.1, nvcuda.dll), loaded when asked: no other tools. In
/// Docker the library is only there with --gpus all.
/// </summary>
public sealed class CudaDriver : INvidiaDriver
{
    private const int ComputeCapabilityMajor = 75; // CU_DEVICE_ATTRIBUTE_COMPUTE_CAPABILITY_MAJOR
    private const int ComputeCapabilityMinor = 76; // CU_DEVICE_ATTRIBUTE_COMPUTE_CAPABILITY_MINOR

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int CuInit(uint flags);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int CuIntOut(out int value);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int CuDeviceGet(out int device, int ordinal);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int CuDeviceGetName(byte[] name, int length, int device);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int CuDeviceGetAttribute(out int value, int attribute, int device);

    public IReadOnlyList<NvidiaDevice> Devices()
    {
        var name = OperatingSystem.IsWindows() ? "nvcuda.dll" : "libcuda.so.1";
        if (!NativeLibrary.TryLoad(name, out var library)) return [];
        try
        {
            T Get<T>(string export) where T : Delegate =>
                Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(library, export));

            if (Get<CuInit>("cuInit")(0) != 0) return [];
            if (Get<CuIntOut>("cuDriverGetVersion")(out var driverVersion) != 0) return [];
            if (Get<CuIntOut>("cuDeviceGetCount")(out var count) != 0) return [];

            var deviceGet = Get<CuDeviceGet>("cuDeviceGet");
            var getName = Get<CuDeviceGetName>("cuDeviceGetName");
            var attribute = Get<CuDeviceGetAttribute>("cuDeviceGetAttribute");
            var devices = new List<NvidiaDevice>();
            for (var i = 0; i < count; i++)
            {
                if (deviceGet(out var device, i) != 0) continue;
                var buffer = new byte[256];
                var deviceName = getName(buffer, buffer.Length, device) == 0
                    ? Encoding.UTF8.GetString(buffer, 0, Math.Max(0, Array.IndexOf(buffer, (byte)0))).Trim()
                    : "NVIDIA GPU";
                if (attribute(out var major, ComputeCapabilityMajor, device) != 0) continue;
                if (attribute(out var minor, ComputeCapabilityMinor, device) != 0) continue;
                devices.Add(new NvidiaDevice(deviceName, driverVersion, major * 10 + minor));
            }

            return devices;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Couldn't ask the NVIDIA driver for its GPUs. Error {ex.Message}");
            return [];
        }
    }
}
