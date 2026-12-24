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
    }
}
