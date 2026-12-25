using System.Reflection;
using Coral.Api.Controllers;
using Xunit;

namespace Coral.Api.Tests;

public class TrackTagsControllerTests
{
    [Fact]
    public void EveryTagEditorEndpoint_IsForAdminsOnly()
    {
        // On the class, so a new endpoint can't be added without it
        Assert.NotNull(typeof(TrackTagsController).GetCustomAttribute<AdminOnlyAttribute>());
        Assert.NotNull(typeof(AlbumCoverController).GetCustomAttribute<AdminOnlyAttribute>());
    }

    [Fact]
    public void TrackIds_IsForEverySignedInUser()
    {
        // Everyone can pick rows: a Shift range on the Tracks page needs the ids of rows not loaded
        var method = typeof(TracksController).GetMethod(nameof(TracksController.TrackIds))!;
        Assert.Null(method.GetCustomAttribute<AdminOnlyAttribute>());
        Assert.Null(typeof(TracksController).GetCustomAttribute<AdminOnlyAttribute>());
        Assert.NotNull(typeof(TracksController).GetCustomAttribute<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>());
    }
}
