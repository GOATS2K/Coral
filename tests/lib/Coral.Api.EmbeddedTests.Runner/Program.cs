using System.Text.Json;
using Coral.Api;
using Coral.Api.EmbeddedTests;
using Coral.Configuration;

// Coral.Api.EmbeddedTests.Runner <data folder>: starts the built-in server on the folder, signs in as the owner,
// prints the library as JSON on a line that starts with "result: ", and stops. Exit code 3, with the holder as
// JSON on that line, when the folder is in use. (The server's log goes to stdout too.)
// With "analyse" after the folder: stops the server in the middle of an analysis and prints what that did. "scan" and
// "scan-dead-file" do that in the middle of a scan.
const string Result = "result: ";

switch (args)
{
    case [var folder, "analyse"]:
        Console.WriteLine(Result + JsonSerializer.Serialize(await StopWhileAnalysing.Run(folder), CoralApi.Json));
        return 0;
    case [var folder, "scan" or "scan-dead-file"]:
        Console.WriteLine(Result + JsonSerializer.Serialize(await StopWhileScanning.Run(folder, args[1] == "scan-dead-file"), CoralApi.Json));
        return 0;
    case not [_]:
        Console.Error.WriteLine("Usage: Coral.Api.EmbeddedTests.Runner <data folder> [analyse | scan | scan-dead-file]");
        return 2;
}

try
{
    await using var coral = await CoralHost.StartEmbedded(new EmbeddedCoralOptions
    {
        DataDirectory = args[0],
        ConfigureServices = NoModelDownload.Use,
    });
    using var api = new CoralApi(new HttpClient(coral.Handler, disposeHandler: false) { BaseAddress = coral.BaseAddress });
    api.SignedInAs(await coral.SignInOwner(CoralApi.Desktop));
    var snapshot = await api.Snapshot();
    Console.WriteLine(Result + JsonSerializer.Serialize(snapshot, CoralApi.Json));
    return 0;
}
catch (DataFolderInUseException e)
{
    Console.WriteLine(Result + JsonSerializer.Serialize(e.Holder, CoralApi.Json));
    return 3;
}
