using System.Reflection;
using Coral.Api.Controllers;
using Coral.Configuration;
using Microsoft.AspNetCore.Authorization;
using Xunit;

namespace Coral.Api.Tests;

/// <summary>GET api/version (Settings › About) and the build info it answers from.</summary>
public class VersionControllerTests
{
    private const string Sha = "4e4eeea0c1d2e3f4a5b6c7d8e9f0a1b2c3d4e5f6";

    [Fact]
    public void Parse_VersionCommitAndDate()
    {
        var b = BuildInfo.Parse($"0.2.0+{Sha}", "2026-12-16T10:00:00+01:00");
        Assert.Equal("0.2.0", b.Version);
        Assert.Equal(Sha, b.Commit);
        Assert.Equal(new DateTimeOffset(2026, 12, 16, 9, 0, 0, TimeSpan.Zero), b.Date);
    }

    [Fact]
    public void Parse_WithoutGit_IsTheVersionAlone()
    {
        var b = BuildInfo.Parse("0.2.0", null);
        Assert.Equal(new BuildInfo("0.2.0", null, null), b);
        Assert.Equal("0.2.0", b.ToString());
    }

    [Fact]
    public void Text_ShortCommitAndDayWithAnEnglishMonth()
    {
        var noon = new DateTimeOffset(2026, 9, 3, 12, 0, 0, TimeSpan.Zero);
        var day = noon.ToLocalTime().Day;
        Assert.Equal($"0.2.0 · 4e4eeea · {day} Sep 2026", BuildInfo.Text("0.2.0", Sha, noon));
        Assert.Equal("0.2.0 · 4e4eeea", BuildInfo.Text("0.2.0", Sha, null));
    }

    [Fact]
    public void Get_WithCommit()
    {
        var date = new DateTimeOffset(2026, 12, 16, 9, 0, 0, TimeSpan.Zero);
        var dto = new VersionController(new BuildInfo("0.2.0", Sha, date)).ServerVersion().Value!;
        Assert.Equal("0.2.0", dto.Version);
        Assert.Equal(Sha, dto.Commit);
        Assert.Equal(date, dto.Date);
    }

    [Fact]
    public void Get_WithoutCommit()
    {
        var dto = new VersionController(new BuildInfo("0.2.0", null, null)).ServerVersion().Value!;
        Assert.Equal("0.2.0", dto.Version);
        Assert.Null(dto.Commit);
        Assert.Null(dto.Date);
    }

    [Fact]
    public void Get_IsForSignedInUsersOnly()
    {
        Assert.NotNull(typeof(VersionController).GetCustomAttribute<AuthorizeAttribute>());
        Assert.Null(typeof(VersionController).GetMethod(nameof(VersionController.ServerVersion))!.GetCustomAttribute<AllowAnonymousAttribute>());
    }

    [Fact]
    public void TheServersBuild_IsTheVersionFile()
    {
        var build = BuildInfo.Of(typeof(VersionController).Assembly);
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "VERSION"))) dir = dir.Parent;
        Assert.NotNull(dir);
        Assert.Equal(File.ReadAllText(Path.Combine(dir.FullName, "VERSION")).Trim(), build.Version);
    }
}
