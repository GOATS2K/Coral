using System.Runtime.InteropServices;
using System.Text;

namespace Coral.Inference.GpuRuntime;

/// <summary>
/// The GPU of an Apple Silicon Mac. ONNX Runtime's macOS package runs the models on it with CoreML, so it needs no
/// files.
/// </summary>
public static class AppleGpu
{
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

    [DllImport("libc", EntryPoint = "sysctlbyname")]
    private static extern int SysctlByName(string name, byte[]? value, ref nint length, IntPtr newValue, nint newLength);
}
