using System.Text.RegularExpressions;

namespace Coral.Desktop.Tests;

/// <summary>
/// Reads the app's code for what <see cref="EveryCommandTests"/> can't reach (code in views): work that can fail with nobody
/// looking, and errors that are thrown away. The rule is in CLAUDE.md, "Coral.Desktop, actions that can fail".
/// </summary>
public class GuardSourceTests
{
    private static readonly string[] Reasons = ["Can't fail:", "Can't log:"];

    private static readonly Dictionary<string, Regex> Rules = new()
    {
        ["async void"] = new(@"\basync void\b"),
        ["an async event handler"] = new(@"(\+=|\bPost\()\s*async\b"),
        ["a task nobody looks at (use .Forget())"] = new(@"(?<![\w.(,] ?)_ = (?!new |\w+ is )"),
        ["an empty catch"] = new(@"\bcatch\b(?!\s*\(OperationCanceledException)[^{};]*\{(\s|//[^\n]*)*\}(?!\s*\w*\))"),
    };

    public static TheoryData<string, bool> Samples => new()
    {
        { "async void Go()", true }, { "x.Click += async (_, _) => { }", true }, { "_ = Load();", true }, { "() => _ = Load()", true },
        { "try { } catch { }", true }, { "catch (IOException)\n{\n    // Fine.\n}", true },
        { "Load().Forget();", false }, { "(_, _) => Go()", false }, { "_ = new MacMenu(a);", false },
        { "catch (OperationCanceledException) { }", false }, { "catch (IOException e) { Log(e); }", false },
        { "catch (X e) when (e.Status is { } status) { return status; }", false },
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
    }
}
