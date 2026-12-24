using Coral.Services.Mixes;
using Microsoft.AspNetCore.SignalR;

namespace Coral.Api;

/// <summary>Tells every app of a changed mix, over the library hub.</summary>
public class MixEvents(IHubContext<LibraryHub, ILibraryHubClient> hub) : IMixEvents
{
    public Task Changed(Guid trackId) => hub.Clients.All.MixChanged(trackId);
}
