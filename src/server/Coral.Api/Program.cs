using System.Globalization;
using Coral.Api;
using Coral.Configuration;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;

// The standalone server. The desktop app hosts the same server in-process (CoralHost.StartEmbedded).
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

WebApplication app;
try
{
    app = CoralServer.Build(new CoralServerOptions { Args = args });
}
catch (DataFolderInUseException e)
{
    Console.Error.WriteLine(e.Holder?.Kind == DataFolderHolderKind.Embedded
        ? $"Coral Desktop is using the data folder {e.Folder}. Close Coral Desktop and start again."
        : $"Another Coral server is using the data folder {e.Folder}. Stop it and start again.");
    return 1;
}
catch (ListenException e)
{
    foreach (var line in e.Lines)
        Console.Error.WriteLine(line);
    return 1;
}

using var folderLock = app.Services.GetRequiredService<DataFolderLock>();
var listen = app.Services.GetRequiredService<ListenAddress>();

// A port in use or an address this computer doesn't have stops the start here, before the workers download or scan
var busy = listen.CheckBeforeStart(app.Configuration);
if (busy != null)
{
    foreach (var line in busy)
        Console.Error.WriteLine(line);
    return 1;
}

try
{
    await CoralServer.InitializeDatabases(app);
}
catch (DatabaseBackupException e)
{
    Console.Error.WriteLine(e.Line);
    Console.Error.WriteLine(e.Detail);
    return 1;
}
catch (DatabaseTooNewException e)
{
    Console.Error.WriteLine(DatabaseTooNewException.Line);
    Console.Error.WriteLine($"The database has changes this server doesn't know: {string.Join(", ", e.Unknown)}");
    return 1;
}

try
{
    await app.StartAsync();
}
catch (Exception e) when (listen.BindErrorLines(e) is { } lines)
{
    // Another program took the port after the check above
    foreach (var line in lines)
        Console.Error.WriteLine(line);
    return 1;
}

var addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()?.Addresses ?? [];
var inCoralImage = listen.Kind == ListenKind.FromHost
                   && string.Equals(Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER"), "true",
                       StringComparison.OrdinalIgnoreCase);
foreach (var line in StartLines.For(addresses, StartLines.OwnAddresses(), inCoralImage,
             fromConfig: listen.Kind != ListenKind.FromHost))
    Console.WriteLine(line);

// Windows: say when the firewall blocks other devices. The COM object can take a moment; the server answers meanwhile
if (OperatingSystem.IsWindows() && StartLines.NetworkPort(addresses) is { } networkPort && Environment.ProcessPath is { } program)
    _ = Task.Run(() => { if (OperatingSystem.IsWindows()) WindowsFirewall.PrintAdvice(program, networkPort); });

await app.WaitForShutdownAsync();
return 0;
