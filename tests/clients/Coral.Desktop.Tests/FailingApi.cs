using System.Collections;
using System.Net;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using Coral.Desktop.Api;

namespace Coral.Desktop.Tests;

/// <summary>How the API fails. The first three go through the real <see cref="CoralApi"/>.</summary>
public enum Fault { Unreachable, NotFound, BrokenJson, Unexpected, NoSession }

/// <summary>
/// An API that works until <see cref="Fault"/> is set. While it works, its answers are made from the return types, so a new
/// endpoint needs nothing here.
/// </summary>
public class FailingApi : DispatchProxy
{
    private readonly Handler _handler = new();
    private CoralApi _real = null!;

    public Fault? Fault { get; set; }
    internal HttpMessageHandler Http => _handler;

    internal static ICoralApi Create(out FailingApi control)
    {
        var api = Create<ICoralApi, FailingApi>();
        control = (FailingApi)(object)api;
        control._handler.Api = control;
        control._real = new CoralApi(new Uri("http://203.0.113.5:5036/"), new Tokens("access", "refresh"), _ => { }, () => { }, control._handler);
        return api;
    }

    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        var type = method!.ReturnType;
        if (typeof(Task).IsAssignableFrom(type) && Fault is null)
            return type == typeof(Task) ? Task.CompletedTask
                : typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(type.GenericTypeArguments[0]).Invoke(null, [Any(type.GenericTypeArguments[0])]);
        if (typeof(Task).IsAssignableFrom(type) && Fault is Tests.Fault.Unexpected) throw new InvalidOperationException($"{method.Name} broke.");
        try
        {
            return method.Invoke(_real, args);
        }
        catch (TargetInvocationException e)
        {
            ExceptionDispatchInfo.Throw(e.InnerException!);
            throw;
        }
    }

    private sealed class Handler : HttpMessageHandler
    {
        public FailingApi Api { get; set; } = null!;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => Api.Fault switch
        {
            Tests.Fault.NotFound => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{\"error\":\"Not found.\"}") }),
            Tests.Fault.BrokenJson => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"a\":") }),
            _ => throw new HttpRequestException("down"),
        };
    }

    /// <summary>Any value of <paramref name="t"/>: two entries in a list, every property set. Throws for what it can't make.</summary>
    internal static object? Any(Type t, int depth = 0)
    {
        t = Nullable.GetUnderlyingType(t) ?? t;
        if (t == typeof(string)) return "name";
        if (t == typeof(Guid)) return Guid.NewGuid();
        if (t == typeof(bool)) return true;
        if (t == typeof(int)) return 2;
        if (t == typeof(long)) return 2L;
        if (t == typeof(double)) return 2.0;
        if (t == typeof(DateTimeOffset)) return DateTimeOffset.UtcNow;
        if (t == typeof(DateTime)) return DateTime.UtcNow;
        if (t.IsEnum) return Enum.GetValues(t).GetValue(0);
        // Deep enough: a type that holds itself ends here.
        if (depth > 7) return t.IsValueType ? Activator.CreateInstance(t) : null;
        if (t.IsGenericType && typeof(IEnumerable).IsAssignableFrom(t) && t.GenericTypeArguments is [var item])
        {
            var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(item))!;
            list.Add(Any(item, depth + 1));
            list.Add(Any(item, depth + 1));
            return list;
        }
        if (t.IsAbstract || t.IsValueType || typeof(Delegate).IsAssignableFrom(t)) throw new NotSupportedException($"Teach FailingApi.Any to make a {t.Name}.");
        var made = RuntimeHelpers.GetUninitializedObject(t);
        foreach (var p in t.GetProperties().Where(p => p.SetMethod is not null && p.GetIndexParameters().Length == 0))
            p.SetValue(made, Any(p.PropertyType, depth + 1));
        return made;
    }
}
