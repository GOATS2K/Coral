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

    // The test build has no RID: the library is in runtimes/<rid>/native, which the host names in
    // NATIVE_DLL_SEARCH_DIRECTORIES (from deps.json, whatever RID the .NET install reports).
    [SkippableFact]
    public void ThisBuild_HasTheLibrary()
    {
        Skip.If(OperatingSystem.IsMacOS() && RuntimeInformation.ProcessArchitecture == Architecture.X64,
            "ONNX Runtime has no osx-x64 library.");
        Assert.Contains(SoundAnalysisSupport.SearchFolders(), f => f.Contains($"runtimes{Path.DirectorySeparatorChar}"));
        Assert.True(SoundAnalysisSupport.CpuLibraryExists(SoundAnalysisSupport.SearchFolders()));
        Assert.Null(SoundAnalysisSupport.Unavailable);
    }

    [Fact]
    public void InOneOfTheFolders_Found()
    {
        var other = Directory.CreateDirectory(Path.Combine(_folder, "other")).FullName;
        var native = Directory.CreateDirectory(Path.Combine(_folder, "runtimes", "linux-x64", "native")).FullName;
        File.WriteAllText(Path.Combine(native, LibraryName), "");
        Assert.True(SoundAnalysisSupport.CpuLibraryExists([other, native]));
        Assert.False(SoundAnalysisSupport.CpuLibraryExists([other]));
    }

    // osx-x64: the publish has no ONNX Runtime library.
    [Fact]
    public void NoLibrary_NotFound() => Assert.False(SoundAnalysisSupport.CpuLibraryExists([_folder]));
}
