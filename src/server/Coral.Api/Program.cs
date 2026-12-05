using Coral.Api;

// The standalone server. The desktop app hosts the same server in-process (CoralHost.StartEmbedded).
var app = CoralServer.Build(new CoralServerOptions { Args = args });
await CoralServer.InitializeDatabases(app);
app.Run();
