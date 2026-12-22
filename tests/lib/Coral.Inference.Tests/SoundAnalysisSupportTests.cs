using System.Runtime.InteropServices;
using Xunit;

namespace Coral.Inference.Tests;

public sealed class SoundAnalysisSupportTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("coral-onnx-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static string LibraryName => OperatingSystem.IsWindows() ? "onnxruntime.dll"
        : OperatingSystem.IsMacOS() ? "libonnxruntime.dylib"
        : "libonnxruntime.so";

    // The test build has no RID: the library is in runtimes/<rid>/native, as for dotnet run.
    [SkippableFact]
    public void ThisBuild_HasTheLibrary()
    {
        Skip.If(OperatingSystem.IsMacOS() && RuntimeInformation.ProcessArchitecture == Architecture.X64,
            "ONNX Runtime has no osx-x64 library.");
        Assert.True(SoundAnalysisSupport.CpuLibraryExists(AppContext.BaseDirectory, RuntimeInformation.RuntimeIdentifier));
        Assert.Null(SoundAnalysisSupport.Unavailable);
    }

    [Fact]
    public void NextToTheApp_Found()
    {
        File.WriteAllText(Path.Combine(_folder, LibraryName), "");
        Assert.True(SoundAnalysisSupport.CpuLibraryExists(_folder, "linux-x64"));
    }

    [Fact]
    public void InRuntimesFolder_Found()
    {
        var native = Directory.CreateDirectory(Path.Combine(_folder, "runtimes", "osx-arm64", "native")).FullName;
        File.WriteAllText(Path.Combine(native, LibraryName), "");
        Assert.True(SoundAnalysisSupport.CpuLibraryExists(_folder, "osx-arm64"));
        Assert.False(SoundAnalysisSupport.CpuLibraryExists(_folder, "osx-x64"));
    }

    // osx-x64: the publish has no ONNX Runtime library.
    [Fact]
    public void NoLibrary_NotFound() => Assert.False(SoundAnalysisSupport.CpuLibraryExists(_folder, "osx-x64"));
}
