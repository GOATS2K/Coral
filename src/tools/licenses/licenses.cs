// The licenses of the NuGet packages in a self-contained publish, .NET's runtime included (the repo's Dockerfile).
//   dotnet run src/tools/licenses/licenses.cs -- <Coral.Api.deps.json> <NuGet packages folder> <Apache-2.0 text> <output folder>
// Writes <output folder>/<package> <version>/ with the package's license and notice files. A package that only names its
// license gets that license's text with its copyright. A package with neither stops the build. PACKAGES.txt lists where
// each package's source is.
// A package can carry someone else's native library. Each one is in Native below, with the file in the package that has its
// notice, and its source. A native library that is not there, or has lost its notice, stops the build too.
using System.Text.Json;
using System.Xml.Linq;

if (args is not [var depsFile, var packagesFolder, var apacheFile, var output])
    return Fail("Usage: licenses.cs <deps.json> <packages folder> <Apache-2.0 text> <output folder>");

const string Mit = """
    Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated
    documentation files (the "Software"), to deal in the Software without restriction, including without limitation the
    rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit
    persons to whom the Software is furnished to do so, subject to the following conditions:

    The above copyright notice and this permission notice shall be included in all copies or substantial portions of the
    Software.

    THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE
    WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR
    COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR
    OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
    """;

// {0} is the package's version. .NET's own runtime is not here: its package has one notice file for all of it.
var native = new Dictionary<string, Native>
{
    ["DuckDB.NET.Bindings.Full"] = new("LICENSE-DuckDB.txt", "DuckDB: https://github.com/duckdb/duckdb v{0}"),
    ["Microsoft.ML.OnnxRuntime"] = new("ThirdPartyNotices.txt", "ONNX Runtime: https://github.com/microsoft/onnxruntime v{0}"),
    ["SkiaSharp.NativeAssets.Linux"] = new("THIRD-PARTY-NOTICES.txt",
        "Skia: https://github.com/mono/skia, at the commit of SkiaSharp's externals/skia"),
    ["SQLite"] = new("LICENSE.txt", "SQLite: https://sqlite.org/ {0}"),
};

using var deps = JsonDocument.Parse(File.ReadAllText(depsFile));
var packages = new List<string>();
var withNative = deps.RootElement.GetProperty("targets").EnumerateObject().SelectMany(target => target.Value.EnumerateObject())
    .Where(library => library.Value.TryGetProperty("native", out _)).Select(library => library.Name).ToHashSet();
foreach (var library in deps.RootElement.GetProperty("libraries").EnumerateObject())
{
    if (library.Value.GetProperty("type").GetString() == "project") continue;

    // "CliWrap/3.10.0", or "runtimepack.Microsoft.NETCore.App.Runtime.linux-x64/11.0.1" for .NET itself
    var parts = library.Name.Split('/');
    var name = parts[0].StartsWith("runtimepack.") ? parts[0]["runtimepack.".Length..] : parts[0];
    var id = name.ToLowerInvariant();
    var package = Path.Combine(packagesFolder, id, parts[1]);
    if (!Directory.Exists(package)) return Fail($"{package} is missing.");

    var target = Directory.CreateDirectory(Path.Combine(output, $"{name} {parts[1]}")).FullName;
    var metadata = XDocument.Load(Path.Combine(package, id + ".nuspec")).Root!.Elements().First();
    XElement? Element(string element) => metadata.Elements().FirstOrDefault(e => e.Name.LocalName == element);
    var license = Element("license")?.Value;
    // The nuspec can name a license file of any name ("COPYING")
    var named = Element("license")?.Attribute("type")?.Value == "file" ? Path.GetFullPath(Path.Combine(package, license!)) : null;
    var files = Directory.GetFiles(package).Where(file => file == named || Has(file, "license") || Has(file, "notice")).ToList();
    foreach (var file in files) File.Copy(file, Path.Combine(target, Path.GetFileName(file)), overwrite: true);
    if (!files.Any(file => file == named || Has(file, "license")))
    {
        var text = license switch
        {
            "MIT" => Mit,
            "Apache-2.0" => File.ReadAllText(apacheFile),
            _ => null,
        };
        if (text == null) return Fail($"{library.Name} has no license file, and licenses.cs has no text for '{license}'.");
        var copyright = Element("copyright")?.Value ?? $"Copyright (c) {Element("authors")?.Value}";
        File.WriteAllText(Path.Combine(target, "LICENSE.txt"),
            $"{name} {parts[1]}\n{copyright}\nLicense: {license}\n\n{text}\n");
    }
    var repository = Element("repository");
    var source = repository?.Attribute("url")?.Value ?? Element("projectUrl")?.Value;
    if (string.IsNullOrEmpty(source)) return Fail($"{library.Name} doesn't say where its source is.");
    packages.Add($"{name} {parts[1]}: {source} {repository?.Attribute("commit")?.Value}".TrimEnd());

    if (!withNative.Contains(library.Name) || parts[0].StartsWith("runtimepack.")) continue;
    if (!native.TryGetValue(name, out var carried)) return Fail($"{library.Name} has a native library that licenses.cs doesn't list.");
    if (!File.Exists(Path.Combine(target, carried.Notice))) return Fail($"{library.Name} has no {carried.Notice}.");
    packages.Add($"  with {string.Format(carried.Source, parts[1])}");
}
File.WriteAllLines(Path.Combine(output, "PACKAGES.txt"), packages);
Console.WriteLine($"Licenses of {packages.Count(line => !line.StartsWith(' '))} packages in {output}");
return 0;

static bool Has(string file, string word) => Path.GetFileName(file).Contains(word, StringComparison.OrdinalIgnoreCase);

static int Fail(string message)
{
    Console.Error.WriteLine(message);
    return 1;
}

/// <param name="Notice">The file in the package with the library's own license or notice.</param>
/// <param name="Source">Where the library's source is.</param>
record Native(string Notice, string Source);
