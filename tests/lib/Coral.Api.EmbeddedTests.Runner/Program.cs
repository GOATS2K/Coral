using System.Text.Json;
using Coral.Api;
using Coral.Api.EmbeddedTests;
using Coral.Configuration;

// Coral.Api.EmbeddedTests.Runner <data folder>: starts the built-in server on the folder, signs in as the owner,
// prints the library as JSON on a line that starts with "result: ", and stops. Exit code 3, with the holder as
// JSON on that line, when the folder is in use. (The server's log goes to stdout too.)
const string Result = "result: ";

if (args.Length != 1)
{
    Console.Error.WriteLine("Usage: Coral.Api.EmbeddedTests.Runner <data folder>");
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
