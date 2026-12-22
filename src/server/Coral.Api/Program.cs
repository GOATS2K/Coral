using Coral.Api;
using Coral.Configuration;

// The standalone server. The desktop app hosts the same server in-process (CoralHost.StartEmbedded).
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

using var folderLock = app.Services.GetRequiredService<DataFolderLock>();
await CoralServer.InitializeDatabases(app);
app.Run();
return 0;
