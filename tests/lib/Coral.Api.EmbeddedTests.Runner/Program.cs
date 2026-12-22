using System.Text.Json;
using Coral.Api;
using Coral.Api.EmbeddedTests;
using Coral.Configuration;

// Coral.Api.EmbeddedTests.Runner <data folder>: starts the built-in server on the folder, signs in as the owner,
// prints the library as JSON on the last line of stdout, and stops. Exit code 3, with the holder as JSON, when the
// folder is in use.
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
    Console.WriteLine(JsonSerializer.Serialize(snapshot, CoralApi.Json));
    return 0;
}
catch (DataFolderInUseException e)
{
    Console.WriteLine(JsonSerializer.Serialize(e.Holder, CoralApi.Json));
    return 3;
}
