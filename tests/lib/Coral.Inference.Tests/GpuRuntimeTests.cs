using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Coral.Inference.GpuRuntime;

namespace Coral.Inference.Tests;

/// <summary>The GPU files: the pinned file, detection, the install check, the extractor and the loader's choice.</summary>
public class GpuRuntimeTests : IDisposable
{
    private readonly string _data = Path.Combine(Path.GetTempPath(), "coral-gpu-" + Guid.NewGuid().ToString("N"));

    public GpuRuntimeTests() => Directory.CreateDirectory(_data);

    public void Dispose()
    {
        if (Directory.Exists(_data)) Directory.Delete(_data, recursive: true);
    }

    // --- the pinned file (also the CI check that it follows the ONNX Runtime in the build) ---

    [Fact]
    public void Pins_MatchTheOnnxRuntimePackageInTheBuild()
    {
        var csproj = File.ReadAllText(Path.Combine(RepoRoot(), "src", "lib", "Coral.Inference", "Coral.Inference.csproj"));
        var version = Regex.Match(csproj, "Include=\"Microsoft.ML.OnnxRuntime\" Version=\"([^\"]+)\"").Groups[1].Value;
        var pins = GpuRuntimePins.Load();

        Assert.Equal(version, pins.OnnxRuntime);
        foreach (var archive in pins.Platforms.Values.SelectMany(p => p.Archives).Where(a => a.Url.Contains("nuget.org")))
        {
            Assert.Contains($"/{version}/", archive.Url);
            // check_pins.py compares it with nuget.org's catalog, with no download.
            Assert.Equal(64, Convert.FromBase64String(archive.Sha512 ?? "").Length);
        }
    }

    [Fact]
    public void Pins_AreWholeForEachPlatform()
    {
        var pins = GpuRuntimePins.Load();
        Assert.Equal(["linux-x64", "win-x64"], pins.Platforms.Keys.Order());
        foreach (var (name, platform) in pins.Platforms)
        {
            var files = platform.Archives.SelectMany(a => a.Files).ToList();
            Assert.Equal(platform.Archives.Sum(a => a.Size), platform.DownloadBytes);
            Assert.Equal(files.Sum(f => f.Size), platform.InstalledBytes);
            Assert.Equal(platform.InstalledBytes + platform.Archives.Max(a => a.Size), platform.SpaceBytes);
            Assert.Contains(files, f => f.Name == platform.OnnxRuntimeLibrary);
            Assert.All(platform.Load, l => Assert.Contains(files, f => f.Name == l));
            Assert.Equal(files.Count, files.Select(f => f.Name).Distinct().Count());
            Assert.All(platform.Archives, a =>
            {
                Assert.StartsWith("https://", a.Url);
                Assert.Matches("^[0-9a-f]{64}$", a.Sha256);
                Assert.Contains(a.Format, new[] { "zip", "tar.xz" });
                Assert.False(string.IsNullOrWhiteSpace(a.Title + a.Does + a.Owner + a.Source), name);
            });
        }
    }

    [Fact]
    public void Platform_IsLinuxOrWindowsOnX64Only()
    {
        Assert.Equal("linux-x64", GpuRuntimePins.PlatformFor(true, false, Architecture.X64));
        Assert.Equal("win-x64", GpuRuntimePins.PlatformFor(false, true, Architecture.X64));
        Assert.Null(GpuRuntimePins.PlatformFor(true, false, Architecture.Arm64));
        Assert.Null(GpuRuntimePins.PlatformFor(false, false, Architecture.X64));
    }

    // --- detection ---

    [Fact]
    public void Detect_NeedsTuringAndADriverForCuda13()
    {
        var pins = GpuRuntimePins.Load();
        GpuDetection Detect(string? platform, params NvidiaDevice[] devices) =>
            NvidiaGpu.Detect(new FakeDriver(devices), pins, platform);

        Assert.Equal(GpuSupport.None, Detect("linux-x64").Support);
        Assert.Equal(GpuSupport.None, Detect("linux-x64", new NvidiaDevice("GTX 1080", 13000, 61)).Support);
        Assert.Equal(GpuSupport.None, Detect(null, new NvidiaDevice("RTX 3080", 13000, 86)).Support);
        Assert.Equal(new GpuDetection(GpuSupport.DriverTooOld, "RTX 3080"),
            Detect("win-x64", new NvidiaDevice("RTX 3080", 12090, 86)));
        Assert.Equal(new GpuDetection(GpuSupport.Usable, "RTX 2060"),
            Detect("linux-x64", new NvidiaDevice("RTX 2060", 13000, 75)));
        Assert.Equal(new GpuDetection(GpuSupport.Usable, "RTX 4090"),
            Detect("linux-x64", new NvidiaDevice("GTX 1080", 13000, 61), new NvidiaDevice("RTX 4090", 13020, 89)));
    }

    [Fact]
    public void CudaDriver_WithNoNvidiaDriver_FindsNothing()
    {
        // No box that runs the tests has an NVIDIA driver; on one that does this still must not throw.
        var devices = new CudaDriver().Devices();
        Assert.NotNull(devices);
    }

    // --- install check and loader choice ---

    [Fact]
    public void Check_NeedsTheStampAndEveryFileAtItsSize()
    {
        var pins = TestPins();
        var folder = new GpuRuntimeFolder(_data);
        Assert.Equal(InstallState.NotInstalled, folder.Check(pins, "linux-x64").State);

        var dir = folder.InstallDirectory(pins);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "libfake.so.13"), "real library bytes\n");
        Assert.Equal(InstallState.Damaged, folder.Check(pins, "linux-x64").State);

        GpuRuntimeFolder.WriteStamp(dir, pins, "linux-x64");
        Assert.Equal(InstallState.Installed, folder.Check(pins, "linux-x64").State);
        Assert.True(OnnxRuntimeLoader.Choose(folder.Check(pins, "linux-x64"), pins, dir).Gpu);

        File.WriteAllText(Path.Combine(dir, "libfake.so.13"), "short");
        var damaged = OnnxRuntimeLoader.Choose(folder.Check(pins, "linux-x64"), pins, dir);
        Assert.False(damaged.Gpu);
        Assert.Equal("The GPU files are damaged. Analysis runs on the CPU.", damaged.Log);

        File.Delete(Path.Combine(dir, "libfake.so.13"));
        Assert.Equal(InstallState.Damaged, folder.Check(pins, "linux-x64").State);
    }

    [Fact]
    public void Check_FilesForAnotherVersion_LoadTheCpuBuild()
    {
        var old = TestPins() with { OnnxRuntime = "1.31.0" };
        var folder = new GpuRuntimeFolder(_data);
        var dir = folder.InstallDirectory(old);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "libfake.so.13"), "real library bytes\n");
        GpuRuntimeFolder.WriteStamp(dir, old, "linux-x64");

        var pins = TestPins();
        var check = folder.Check(pins, "linux-x64");
        Assert.Equal(new InstallCheck(InstallState.OtherVersion, "1.31.0"), check);
        var choice = OnnxRuntimeLoader.Choose(check, pins, folder.InstallDirectory(pins));
        Assert.False(choice.Gpu);
        Assert.Equal("The GPU files are for ONNX Runtime 1.31.0. This Coral uses 1.32.0. Analysis runs on the CPU.", choice.Log);
        Assert.Equal("The GPU files are not installed. Analysis runs on the CPU.",
            OnnxRuntimeLoader.Choose(new InstallCheck(InstallState.NotInstalled), pins, "").Log);
    }

    [Fact]
    public void RemoveOtherVersions_DeletesOnlyInstallsForAnotherOnnxRuntime()
    {
        var pins = TestPins();
        var folder = new GpuRuntimeFolder(_data);
        var current = folder.InstallDirectory(pins);
        var old = folder.InstallDirectory(pins with { OnnxRuntime = "1.31.0" });
        var newer = folder.InstallDirectory(pins with { OnnxRuntime = "1.33.0" });
        foreach (var dir in new[] { current, old, newer }) Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(old, "libonnxruntime.so"), "old");
        var staging = folder.NewStaging();

        folder.RemoveOtherVersions(pins);

        Assert.True(Directory.Exists(current));
        Assert.True(Directory.Exists(staging));
        Assert.False(Directory.Exists(old));
        Assert.False(Directory.Exists(newer));
    }

    [Fact]
    public void CleanUp_DeletesStagingFolders_AndAMarkedInstall()
    {
        var pins = TestPins();
        var folder = new GpuRuntimeFolder(_data);
        var staging = folder.NewStaging();
        var dir = folder.InstallDirectory(pins);
        Directory.CreateDirectory(dir);

        folder.CleanUp();
        Assert.False(Directory.Exists(staging));
        Assert.True(Directory.Exists(dir));

        folder.MarkForRemoval();
        folder.CleanUp();
        Assert.False(Directory.Exists(dir));
        Assert.False(folder.RemovePending);
    }

    // --- extractor ---

    [Fact]
    public async Task Extract_TarXz_TakesOnlyThePinnedFiles()
    {
        var archive = TestPins().For("linux-x64")!.Archives[0];
        await ArchiveExtractor.ExtractAsync(Path.Combine("Fixtures", "gpu-fake.tar.xz"), archive, _data, CancellationToken.None);

        Assert.Equal(["libfake.so.13"], Directory.GetFiles(_data).Select(Path.GetFileName));
        Assert.Equal("real library bytes\n", File.ReadAllText(Path.Combine(_data, "libfake.so.13")));
    }

    [Fact]
    public async Task Extract_AFileWithAnotherHash_Fails()
    {
        var archive = TestPins().For("linux-x64")!.Archives[0];
        var wrong = archive with { Files = [archive.Files[0] with { Sha256 = new string('0', 64) }] };
        await Assert.ThrowsAsync<GpuChecksumException>(() =>
            ArchiveExtractor.ExtractAsync(Path.Combine("Fixtures", "gpu-fake.tar.xz"), wrong, _data, CancellationToken.None));
    }

    [Fact]
    public async Task Extract_AMissingFile_Fails()
    {
        var archive = TestPins().For("linux-x64")!.Archives[0];
        var missing = archive with { Files = [archive.Files[0] with { Path = "cuda_fake-archive/lib/libother.so.13" }] };
        await Assert.ThrowsAsync<GpuChecksumException>(() =>
            ArchiveExtractor.ExtractAsync(Path.Combine("Fixtures", "gpu-fake.tar.xz"), missing, _data, CancellationToken.None));
    }

    // --- nothing leaves the target folder (the archives are pinned by hash too; this holds without that) ---

    [Theory]
    [InlineData("../outside.so")]
    [InlineData("..")]
    [InlineData("/etc/outside.so")]
    [InlineData("sub/outside.so")]
    [InlineData("..\\outside.dll")]
    [InlineData("C:outside.dll")]
    [InlineData("")]
    public async Task Extract_RefusesAPinnedNameThatLeavesTheFolder(string name)
    {
        var target = Path.Combine(_data, "target");
        Directory.CreateDirectory(target);
        var archive = TestPins().For("linux-x64")!.Archives[0];
        var leaving = archive with { Files = [archive.Files[0] with { Name = name }] };

        var error = await Assert.ThrowsAsync<GpuChecksumException>(() =>
            ArchiveExtractor.ExtractAsync(Path.Combine("Fixtures", "gpu-fake.tar.xz"), leaving, target, CancellationToken.None));
        Assert.Contains("leaves the GPU folder", error.Message);
        Assert.Empty(Directory.GetFileSystemEntries(target));
        Assert.Equal(["target"], Directory.GetFileSystemEntries(_data).Select(Path.GetFileName));
    }

    [Fact]
    public async Task Extract_EntriesNamedOutsideTheFolder_LandInsideUnderTheirPinnedName()
    {
        // Fixtures/gpu-hostile.tar.xz: "../outside.so", "/abs/outside.so", and links to /etc/passwd and "../../outside.so".
        var target = Path.Combine(_data, "target");
        Directory.CreateDirectory(target);
        var archive = Hostile(
            new GpuFile("../outside.so", "outside.so", 7, Sha("escape\n")),
            new GpuFile("/abs/outside.so", "absolute.so", 9, Sha("absolute\n")));

        await ArchiveExtractor.ExtractAsync(Path.Combine("Fixtures", "gpu-hostile.tar.xz"), archive, target, CancellationToken.None);

        Assert.Equal(["absolute.so", "outside.so"], Directory.GetFiles(target).Select(Path.GetFileName).Order());
        Assert.Equal(["target"], Directory.GetFileSystemEntries(_data).Select(Path.GetFileName));
    }

    [Theory]
    [InlineData("lib/link.so")]
    [InlineData("lib/up.so")]
    public async Task Extract_NeverFollowsALink(string link)
    {
        var target = Path.Combine(_data, "target");
        Directory.CreateDirectory(target);
        var archive = Hostile(new GpuFile(link, "link.so", 7, Sha("escape\n")));

        // A link is not a regular file: it is never read or made, so the pinned file is missing.
        await Assert.ThrowsAsync<GpuChecksumException>(() =>
            ArchiveExtractor.ExtractAsync(Path.Combine("Fixtures", "gpu-hostile.tar.xz"), archive, target, CancellationToken.None));
        Assert.Empty(Directory.GetFileSystemEntries(target));
        Assert.Equal(["target"], Directory.GetFileSystemEntries(_data).Select(Path.GetFileName));
    }

    [Fact]
    public async Task Extract_ZipEntryNamedOutsideTheFolder_LandsInside()
    {
        var target = Path.Combine(_data, "target");
        Directory.CreateDirectory(target);
        var zip = Path.Combine(_data, "hostile.zip");
        using (var archive = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create))
        {
            using var writer = new StreamWriter(archive.CreateEntry("../../outside.dll").Open());
            writer.Write("escape\n");
        }

        var pinned = Hostile(new GpuFile("../../outside.dll", "outside.dll", 7, Sha("escape\n"))) with { Format = "zip" };
        await ArchiveExtractor.ExtractAsync(zip, pinned, target, CancellationToken.None);

        Assert.Equal(["outside.dll"], Directory.GetFiles(target).Select(Path.GetFileName));
        Assert.Equal(["hostile.zip", "target"], Directory.GetFileSystemEntries(_data).Select(Path.GetFileName).Order());
        Assert.False(File.Exists(Path.GetFullPath(Path.Combine(target, "../../outside.dll"))));
    }

    private static GpuArchive Hostile(params GpuFile[] files) =>
        new("hostile", "Hostile", "Does a thing.", "NVIDIA", "example.test", "https://example.test/gpu-hostile.tar.xz",
            0, new string('0', 64), "tar.xz", files);

    private static string Sha(string text) =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)));

    /// <summary>
    /// The real archives, extracted by Coral's own code: every pinned file comes out with its pinned size and sha256.
    /// Runs only with CORAL_GPU_CACHE set to the folder pin.py downloaded the archives to (about 4 GB).
    /// </summary>
    [SkippableFact]
    public async Task RealArchives_GiveEveryPinnedFile()
    {
        var cache = Environment.GetEnvironmentVariable("CORAL_GPU_CACHE");
        Skip.If(string.IsNullOrEmpty(cache), "Set CORAL_GPU_CACHE to pin.py's cache folder.");
        foreach (var (platform, pins) in GpuRuntimePins.Load().Platforms)
        {
            var target = Path.Combine(_data, platform);
            Directory.CreateDirectory(target);
            foreach (var archive in pins.Archives)
            {
                var path = Path.Combine(cache!, archive.Url[(archive.Url.LastIndexOf('/') + 1)..]);
                Assert.Equal(archive.Size, new FileInfo(path).Length);
                await ArchiveExtractor.ExtractAsync(path, archive, target, CancellationToken.None);
            }

            Assert.Equal(pins.Archives.Sum(a => a.Files.Count), Directory.GetFiles(target).Length);
            Assert.Equal(pins.InstalledBytes, Directory.GetFiles(target).Sum(f => new FileInfo(f).Length));
        }
    }

    /// <summary>One tar.xz archive: Fixtures/gpu-fake.tar.xz (a header, a library and a symlink to it).</summary>
    private static GpuRuntimePins TestPins()
    {
        var file = new GpuFile("cuda_fake-archive/lib/libfake.so.13.0.1", "libfake.so.13", 19,
            "f5d3c2028cccf04f9934c1a5c531501390b5bbcaf734fbdc63f84965c0064e46");
        var archive = new GpuArchive("fake", "Fake", "Does a thing.", "NVIDIA", "example.test",
            "https://example.test/gpu-fake.tar.xz", 256,
            "c49c587c86b80b4492f7ffcaa5fc5a5b0f74aade2644713222731aaf19492403", "tar.xz", [file]);
        var platform = new GpuPlatformPins(256, 19, 275, "libfake.so.13", ["libfake.so.13"], [archive]);
        return new GpuRuntimePins("1.32.0", "13.0.2", "9.29.0", 13000, "580", 75,
            new Dictionary<string, GpuPlatformPins> { ["linux-x64"] = platform });
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Coral.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("Coral.sln");
    }

    private sealed class FakeDriver(NvidiaDevice[] devices) : INvidiaDriver
    {
        public IReadOnlyList<NvidiaDevice> Devices() => devices;
    }
}
