using System.Reflection;
using System.Text.Json;
using Coral.Api.Controllers;
using Coral.Database;
using Coral.Database.Models;
using Coral.Dto;
using Coral.Dto.Models;
using Coral.Services;
using Coral.Services.Models;
using Coral.TestProviders;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;

namespace Coral.Api.Tests;

/// <summary>
/// GET api/tracks/{id}/file: the file's path for admins (Show in Explorer on the server's computer).
/// GET api/tracks/{id}/file-info: the file's name, size and audio MD5 for Track details, and its folder for admins.
/// </summary>
public class TrackFileControllerTests(DatabaseFixture fixture) : TransactionTestBase(fixture)
{
    // With the slashes of this system, as Path.GetDirectoryName gives them
    private static readonly string Folder = Path.Combine($"{Path.DirectorySeparatorChar}music", "Lil Souljah - Souljah (2009) [WEB]");
    private const string Name = "01 Lil Souljah.flac";
    private readonly ICurrentUser _currentUser = Substitute.For<ICurrentUser>();
    private readonly List<string> _md5Reads = [];

    private TracksController Tracks()
    {
        var library = Substitute.For<ILibraryService>();
        library.GetTrack(Arg.Any<Guid>()).Returns(null as Coral.Database.Models.Track);
        library.GetTrack(TestDatabase.LilSouljah.Id).Returns(_ => TestDatabase.Context.Tracks
            .Include(t => t.AudioFile).First(t => t.Id == TestDatabase.LilSouljah.Id));
        library.GetTrackFile(Arg.Any<Guid>()).Returns(call => new LibraryService(TestDatabase.Context, null!, null!, null!, null!, null!)
            .GetTrackFile(call.Arg<Guid>()));
        var md5 = new AudioMd5Reader(path => { _md5Reads.Add(path); return "6EB5A6A61A7B57189FDC0D287554E09F"; }, TimeSpan.FromSeconds(30), 1);
        return new(library, null!, null!, new UserService(TestDatabase.Context, new PasswordHasher<User>()), _currentUser, md5)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
    }

    [Fact]
    public async Task GivesThePath()
    {
        var file = TestDatabase.Context.Tracks.Include(t => t.AudioFile).First(t => t.Id == TestDatabase.LilSouljah.Id).AudioFile;
        file.FilePath = "/music/Lil Souljah/01 Lil Souljah.flac";
        await TestDatabase.Context.SaveChangesAsync();

        var result = Assert.IsType<OkObjectResult>((await Tracks().TrackFile(TestDatabase.LilSouljah.Id)).Result);
        Assert.Equal("/music/Lil Souljah/01 Lil Souljah.flac", Assert.IsType<TrackFileDto>(result.Value).Path);
    }

    [Fact]
    public async Task Unknown_Is404()
    {
        var result = Assert.IsType<NotFoundObjectResult>((await Tracks().TrackFile(Guid.NewGuid())).Result);
        Assert.Equal("This track isn’t in the library.", Assert.IsType<ApiError>(result.Value).Error);
    }

    [Fact]
    public void OnlyAdmins() =>
        Assert.NotNull(typeof(TracksController).GetMethod(nameof(TracksController.TrackFile))!.GetCustomAttribute<AdminOnlyAttribute>());

    private async Task<User> SignIn(UserRole role)
    {
        var user = new User { Id = Guid.NewGuid(), Username = "lena", PasswordHash = "x", Role = role };
        TestDatabase.Context.Users.Add(user);
        await TestDatabase.Context.SaveChangesAsync();
        _currentUser.Id.Returns(user.Id);
        return user;
    }

    private async Task Store(string path, decimal size, string? codec)
    {
        var file = TestDatabase.Context.Tracks.Include(t => t.AudioFile).First(t => t.Id == TestDatabase.LilSouljah.Id).AudioFile;
        (file.FilePath, file.FileSizeInBytes, file.Codec) = (path, size, codec);
        await TestDatabase.Context.SaveChangesAsync();
    }

    private async Task<TrackFileInfoDto> Info() => Assert.IsType<TrackFileInfoDto>(
        Assert.IsType<OkObjectResult>((await Tracks().TrackFileInfo(TestDatabase.LilSouljah.Id)).Result).Value);

    [Fact]
    public async Task Info_Admin_GetsTheFolder()
    {
        await SignIn(UserRole.Admin);
        // Over 2 GB: a long mix
        await Store($"{Folder}/{Name}", 3_161_729_900, "flac");

        Assert.Equal(new TrackFileInfoDto
        {
            FileName = Name, SizeInBytes = 3_161_729_900, AudioMd5 = "6EB5A6A61A7B57189FDC0D287554E09F", Folder = Folder,
        }, await Info());
        Assert.Equal([$"{Folder}/{Name}"], _md5Reads);
    }

    [Fact]
    public async Task Info_ReadsTheSizeAndTheTimeFromTheDisk()
    {
        var path = Path.Combine(Path.GetTempPath(), $"coral-file-info-{Guid.NewGuid():N}.mp3");
        var written = new DateTime(2024, 5, 1, 10, 0, 0, DateTimeKind.Utc);
        File.WriteAllBytes(path, new byte[7]);
        File.SetLastWriteTimeUtc(path, written);
        await Store(path, 4, "mp3"); // an older size: the file changed since the last scan
        try
        {
            Assert.Equal((7, written), ((await Info()).SizeInBytes, (await Info()).ModifiedAt));
        }
        finally
        {
            File.Delete(path);
        }
        // Not there now: the last size, and no time
        Assert.Equal((4, null), ((await Info()).SizeInBytes, (await Info()).ModifiedAt));
    }

    [Fact]
    public async Task Info_User_GetsNoPartOfThePath()
    {
        await SignIn(UserRole.User);
        await Store($"{Folder}/{Name}", 31_617_299, "flac");

        var info = await Info();
        Assert.Null(info.Folder);
        Assert.Equal(Name, info.FileName);
        Assert.Equal("6EB5A6A61A7B57189FDC0D287554E09F", info.AudioMd5);
        var json = JsonSerializer.Serialize(info);
        Assert.DoesNotContain("music", json);
        Assert.DoesNotContain("Souljah (2009)", json);
        Assert.DoesNotContain("/", json);
    }

    [Fact]
    public async Task Info_FormerAdmin_GetsNoFolder()
    {
        var user = await SignIn(UserRole.Admin);
        await Store($"{Folder}/{Name}", 1, "flac");
        Assert.Equal(Folder, (await Info()).Folder);

        user.Role = UserRole.User;
        await TestDatabase.Context.SaveChangesAsync();
        Assert.Null((await Info()).Folder);
    }

    [Fact]
    public async Task Info_NoUser_GetsNoFolder()
    {
        await Store($"{Folder}/{Name}", 1, "flac");
        Assert.Null((await Info()).Folder);
    }

    [Theory]
    [InlineData("mp3")]
    [InlineData("aac")]
    [InlineData(null)]
    public async Task Info_OtherFormats_ReadNoMd5(string? codec)
    {
        await Store($"{Folder}/01 Lil Souljah.mp3", 1, codec);
        Assert.Null((await Info()).AudioMd5);
        Assert.Empty(_md5Reads);
    }

    [Fact]
    public async Task Info_Unknown_Is404()
    {
        var result = Assert.IsType<NotFoundObjectResult>((await Tracks().TrackFileInfo(Guid.NewGuid())).Result);
        Assert.Equal("This track isn’t in the library.", Assert.IsType<ApiError>(result.Value).Error);
    }
}
