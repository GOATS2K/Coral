using System.Reflection;
using System.Reflection.Emit;
using Avalonia.Headless.XUnit;
using Coral.Desktop.Services;

namespace Coral.Desktop.Tests;

/// <summary>A try copy (.kiruna/try-desktop.ps1, -p:CoralTryTask=&lt;task&gt;) names its task in the window title.</summary>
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
