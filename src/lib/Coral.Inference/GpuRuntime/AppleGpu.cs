using System.Runtime.InteropServices;
using System.Text;

namespace Coral.Inference.GpuRuntime;

/// <summary>
/// The GPU of an Apple Silicon Mac. ONNX Runtime's macOS package runs the models on it with CoreML, so it needs no
/// files.
/// </summary>
public static class AppleGpu
{
    private const string CoreGraphics = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    private const string Metal = "/System/Library/Frameworks/Metal.framework/Metal";
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

    private static readonly Lazy<bool> MetalGpu = new(FindMetalGpu);

    /// <summary>The chip's name ("Apple M1 Pro"), or null when this isn't an Apple Silicon Mac.</summary>
    public static string? Name()
    {
        if (!OperatingSystem.IsMacOS() || RuntimeInformation.OSArchitecture != Architecture.Arm64) return null;
        try
        {
            nint size = 0;
            if (SysctlByName("machdep.cpu.brand_string", null, ref size, IntPtr.Zero, 0) != 0 || size <= 1) return "Apple GPU";
            var buffer = new byte[size];
            if (SysctlByName("machdep.cpu.brand_string", buffer, ref size, IntPtr.Zero, 0) != 0) return "Apple GPU";
            var name = Encoding.UTF8.GetString(buffer, 0, (int)size).TrimEnd('\0').Trim();
            return name.Length > 0 ? name : "Apple GPU";
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return "Apple GPU";
        }
    }

    /// <summary>
    /// Whether Metal finds a GPU for this process. Without one (a sandbox that hides the GPU), CoreML's first model
    /// call writes to address 0 and ends the process. True when Metal can't be asked: CoreML is then tried as usual.
    /// Asked once.
    /// </summary>
    public static bool HasMetalGpu() => MetalGpu.Value;

    private static bool FindMetalGpu()
    {
        if (!OperatingSystem.IsMacOS()) return false;
        try
        {
            // Metal needs CoreGraphics in the process to find the GPUs, and a console program doesn't link it
            // (Apple's documentation of MTLCreateSystemDefaultDevice).
            NativeLibrary.Load(CoreGraphics);
            var devices = MTLCopyAllDevices();
            if (devices == IntPtr.Zero) return false;
            var count = CFArrayGetCount(devices);
            CFRelease(devices);
            return count > 0;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return true;
        }
    }

    /// <summary>Metal/MTLDevice.h: a list (NSArray, the same as a CFArray) that the caller releases.</summary>
    [DllImport(Metal)]
    private static extern IntPtr MTLCopyAllDevices();

    /// <summary>CoreFoundation/CFArray.h</summary>
    [DllImport(CoreFoundation)]
    private static extern nint CFArrayGetCount(IntPtr array);

    /// <summary>CoreFoundation/CFBase.h</summary>
    [DllImport(CoreFoundation)]
    private static extern void CFRelease(IntPtr value);

    [DllImport("libc", EntryPoint = "sysctlbyname")]
    private static extern int SysctlByName(string name, byte[]? value, ref nint length, IntPtr newValue, nint newLength);
}
