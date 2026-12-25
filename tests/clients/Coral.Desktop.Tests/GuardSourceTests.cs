using System.Text.RegularExpressions;

namespace Coral.Desktop.Tests;

/// <summary>
/// Reads the app's code for what <see cref="EveryCommandTests"/> can't reach (code in views): work that can fail with nobody
/// looking, and errors that are thrown away. The rule is in CLAUDE.md, "Coral.Desktop, actions that can fail".
/// </summary>
public class GuardSourceTests
{
    private static readonly string[] Reasons = ["Can't fail:", "Can't log:", "Not a failure:"];

    private static readonly Dictionary<string, Regex> Rules = new()
    {
        ["async void"] = new(@"\basync void\b"),
        ["an async event handler"] = new(@"(\+=|\bPost\()\s*async\b"),
        ["a task nobody looks at (use .Forget())"] = new(@"(?<![\w.(,] ?)_ = (?!new |\w+ is )"),
    };

    public static TheoryData<string, bool> Samples => new()
    {
        { "async void Go()", true }, { "x.Click += async (_, _) => { }", true }, { "_ = Load();", true }, { "() => _ = Load()", true },
        { "try { } catch { }", true }, { "catch (IOException)\n{\n    // Fine.\n}", true },
        { "catch (IOException) { return null; }", true }, { "catch (X e) when (e.Status is { } status)\n{\n    Status = null;\n}", true },
        { "catch (IOException) { throw; }", false }, { "catch (IOException e) { return e.Message; }", false },
        { "catch (IOException)\n{\n    // Not a failure: no file yet.\n    return null;\n}", false },
        { "void Start() => Task.Run(() => { Go(); });", true }, { "{\n    Task.Run(Go);\n}", true },
        { "void Start() => Task.Run(() => { Go(); }).Forget();", false }, { "{\n    var run = Task.Run(Go);\n}", false }, { "Task Start() => Task.Run(Go);", false },
        { "Load().Forget();", false }, { "(_, _) => Go()", false }, { "_ = new MacMenu(a);", false },
        { "catch (OperationCanceledException) { }", false }, { "catch (IOException e) { Log(e); }", false },
        { "catch (X e) when (e.Status is { } status) { return Refused(status, e); }", false },
        { "// Can't fail: only a number.\n_ = Load();", false },
    };

    [Theory, MemberData(nameof(Samples))]
    public void The_rules_find_what_they_should(string code, bool found) => Assert.Equal(found, Problems(code).Any());

    [Fact]
    public void Nothing_fails_unseen()
    {
        var app = Path.Combine(SettingsVersionTests.RepoRoot(), "src", "clients", "Coral.Desktop");
        var files = Directory.EnumerateFiles(app, "*.cs", SearchOption.AllDirectories)
            .Where(f => !Path.GetRelativePath(app, f).Split(Path.DirectorySeparatorChar).Any(d => d is "obj" or "bin")).ToList();
        Assert.True(files.Count > 100);
        var problems = files.SelectMany(f => Problems(File.ReadAllText(f)).Select(p => $"{Path.GetRelativePath(app, f)}:{p}")).ToList();
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    /// <summary>What it finds, or the line before or after it, can say why it can't fail.</summary>
    private static IEnumerable<string> Problems(string code)
    {
        var lines = code.ReplaceLineEndings("\n").Split('\n');
        var text = string.Join('\n', lines);
        foreach (var (what, rule) in Rules)
            foreach (Match m in rule.Matches(text))
            {
                var line = text[..m.Index].Count(c => c == '\n');
                var last = line + m.Value.Count(c => c == '\n');
                if (!lines[Math.Max(0, line - 1)..Math.Min(lines.Length, last + 2)].Any(l => Reasons.Any(l.Contains))) yield return $"{line + 1}: {what}";
            }
        // Work started where nobody keeps its task: as a statement, or as all a void method does.
        foreach (Match m in Regex.Matches(text, @"(?:\bvoid \w+\([^)]*\)\s*=>|[;{}])\s*Task\.Run\("))
        {
            var after = m.Index + m.Length;
            if (!text[(after + Block(text, after, '(', ')').Length)..].StartsWith(".Forget(", StringComparison.Ordinal))
                yield return $"{text[..after].Count(c => c == '\n') + 1}: a task nobody looks at (use .Forget())";
        }
        foreach (Match m in Regex.Matches(text, @"\bcatch\b(?!\s*\(OperationCanceledException)(\s*\(\w[\w.]*\s*(?<e>\w+)?\))?(\s*when\s*(?<w>\((?:[^()]|\((?:[^()]|\([^()]*\))*\))*\)))?\s*\{"))
        {
            var body = Block(text, m.Index + m.Length);
            var error = m.Groups["e"].Value;
            if (Regex.IsMatch(body, @"\bthrow\b|Console\.Error|\bLog\(") || error.Length > 0 && Regex.IsMatch(body, $@"\b{error}\b") || Reasons.Any(body.Contains)) continue;
            yield return $"{text[..m.Index].Count(c => c == '\n') + 1}: a catch that drops the error (log it, or say \"Not a failure: why\")";
        }
    }

    /// <summary>From after a { to its } (or another pair).</summary>
    private static string Block(string text, int start, char open = '{', char close = '}')
    {
        var end = start;
        for (var depth = 1; end < text.Length && depth > 0; end++) depth += text[end] == open ? 1 : text[end] == close ? -1 : 0;
        return text[start..end];
    }
}
