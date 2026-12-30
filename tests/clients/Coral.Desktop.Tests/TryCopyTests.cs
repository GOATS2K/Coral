using System.Reflection;
using System.Reflection.Emit;
using Avalonia.Headless.XUnit;
using Coral.Desktop.Services;

namespace Coral.Desktop.Tests;

/// <summary>A try copy (.kiruna/try-desktop.ps1, -p:CoralTryTask=&lt;task&gt;) names its task in the window title.</summary>
[Collection(nameof(Snapshots))]
public class TryCopyTests
{
    [Fact]
    public void ANormalBuildIsCalledCoral()
    {
        Assert.Null(TryCopy.Task);
        Assert.Equal("Coral", TryCopy.Title);
        Assert.Equal("Coral", TryCopy.TitleFor(null));
        Assert.Equal("Coral", TryCopy.TitleFor(""));
    }

    [Fact]
    public void ATryCopyNamesItsTask() => Assert.Equal("Coral (try 429)", TryCopy.TitleFor("429"));

    [Fact]
    public void TheTaskComesFromTheBuildsMetadata()
    {
        var ctor = typeof(AssemblyMetadataAttribute).GetConstructor([typeof(string), typeof(string)])!;
        var built = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("TryCopyProbe"), AssemblyBuilderAccess.Run,
            [new CustomAttributeBuilder(ctor, [TryCopy.MetadataKey, "429"])]);
        Assert.Equal("429", TryCopy.TaskOf(built));
        Assert.Null(TryCopy.TaskOf(typeof(TryCopyTests).Assembly));
    }

    private static readonly string Local = Path.Combine(TestTemp.Root, "local");
    private static readonly string TryData = Path.Combine(Local, "Coral Try", "data");

    [Fact]
    public void ATryCopyStartedByHandUsesTheCoralTryFolder()
    {
        Assert.Equal(TryData, AppData.OverrideFor(null, "429", Local));
        Assert.Equal(TryData, AppData.OverrideFor("", "429", Local));
        Assert.Equal(Path.Combine(TryData, "server"), TryCopy.ServerDataFor("429", null, AppData.RootFor(AppData.OverrideFor(null, "429", Local))));
        Assert.Equal(Path.Combine(TryData, "server"), TryCopy.ServerDataFor("429", "", TryData));
    }

    [Fact]
    public void ATryCopyKeepsTheFoldersItIsGiven()
    {
        var given = Path.Combine(TestTemp.Root, "given");
        Assert.Equal(given, AppData.OverrideFor(given, "429", Local));
        Assert.Null(TryCopy.ServerDataFor("429", Path.Combine(given, "server"), given)); // CORAL_Paths__Data set: left alone
        Assert.Equal(Path.Combine(given, "server"), TryCopy.ServerDataFor("429", null, given)); // only the app's: the server's goes beside it
    }

    [Fact]
    public void ANormalBuildKeepsTheUsersFolders()
    {
        Assert.Null(AppData.OverrideFor(null, null, Local));
        Assert.Null(AppData.OverrideFor(null, "", Local));
        Assert.EndsWith("Coral Desktop", AppData.RootFor(AppData.OverrideFor(null, null, Local)));
        Assert.Null(TryCopy.ServerDataFor(null, null, AppData.Root));
        var given = Path.Combine(TestTemp.Root, "given");
        Assert.Equal(given, AppData.OverrideFor(given, null, Local));
    }

    [Fact]
    public void ANormalBuildSetsNoServerData()
    {
        var before = Environment.GetEnvironmentVariable(TryCopy.ServerDataVariable);
        TryCopy.KeepServerDataApart();
        Assert.Equal(before, Environment.GetEnvironmentVariable(TryCopy.ServerDataVariable));
    }

    /// <summary>The script starts the copy in the same folders the app picks by itself.</summary>
    [Fact]
    public void TheScriptUsesTheSameFolders()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "VERSION"))) dir = dir.Parent;
        var script = File.ReadAllText(Path.Combine(dir!.FullName, ".kiruna", "try-desktop.ps1"));
        Assert.Contains($"+ '\\{AppData.TryFolder}'", script);
        Assert.Contains("Data       = \"$root\\data\"", script);
        Assert.Contains("ServerData = \"$root\\data\\server\"", script);
        Assert.Contains($"-p:{TryCopy.MetadataKey}=", script);
    }

    [AvaloniaFact]
    public async Task TheWindowsAreCalledCoral()
    {
        var ui = await ViewShell.Create(name: "try-title");
        var window = ui.Window();
        Assert.Equal("Coral", window.Title);
        Assert.Equal("Coral", new Views.MiniPlayerWindow(window).Title);
        window.Close();
    }
}
