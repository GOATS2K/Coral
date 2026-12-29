using System.Reflection;
using Avalonia.Headless.XUnit;
using Xunit;

namespace Coral.Desktop.Tests;

public class SharedStateTests
{
    /// <summary>
    /// A test with a window shares the app's session, theme and <c>DownloadStore.Current</c> with the whole process:
    /// beside another test it changes what that one sees, and it fails at random.
    /// </summary>
    [Fact]
    public void TestsWithAWindowRunAlone()
    {
        var types = typeof(SharedStateTests).Assembly.GetTypes();
        var alone = types.SelectMany(t => t.GetCustomAttributesData())
            .Where(a => a.AttributeType == typeof(CollectionDefinitionAttribute)
                && a.NamedArguments.Any(n => n is { MemberName: nameof(CollectionDefinitionAttribute.DisableParallelization), TypedValue.Value: true }))
            .Select(a => (string)a.ConstructorArguments[0].Value!).ToHashSet();
        var beside = types.Where(t => t.GetMethods().Any(m => m.GetCustomAttributes().Any(a => a is AvaloniaFactAttribute or AvaloniaTheoryAttribute)))
            .Where(t => t.GetCustomAttributesData().FirstOrDefault(a => a.AttributeType == typeof(CollectionAttribute))
                ?.ConstructorArguments[0].Value is not string name || !alone.Contains(name))
            .Select(t => t.Name).Order();
        Assert.True(!beside.Any(), $"Add [Collection(nameof(Snapshots))] to {string.Join(", ", beside)}");
    }
}
