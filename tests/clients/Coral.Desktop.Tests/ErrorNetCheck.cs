using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using Coral.Desktop.Services;
using Xunit.Sdk;

[assembly: Coral.Desktop.Tests.ErrorNetCheck]

namespace Coral.Desktop.Tests;

/// <summary>An error a test throws on purpose, to see the net catch it.</summary>
internal sealed class ExpectedError(string message) : Exception(message);

/// <summary>
/// Fails a test when the app's error net (<see cref="ErrorNet"/>) caught something, so the net never hides a bug. Tests of
/// other collections run at the same time, so the error can be theirs: its stack says where it came from.
/// </summary>
[AttributeUsage(AttributeTargets.Assembly)]
public sealed class ErrorNetCheckAttribute : BeforeAfterTestAttribute
{
    private static readonly ConcurrentQueue<Exception> Caught = new();

    [ModuleInitializer]
    internal static void Listen() => ErrorNet.Caught = e =>
    {
        if (e is not ExpectedError) Caught.Enqueue(e);
    };

    public override void After(MethodInfo methodUnderTest)
    {
        var errors = new List<Exception>();
        while (Caught.TryDequeue(out var e)) errors.Add(e);
        if (errors.Count > 0) throw new AggregateException("The error net caught an error the app should handle or not make.", errors);
    }
}
