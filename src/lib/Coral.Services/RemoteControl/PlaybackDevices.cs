using Coral.Database;
using Coral.Database.Models;
using Coral.Dto.RemoteControl;
using Microsoft.EntityFrameworkCore;
using OS = Coral.Database.Models.OperatingSystem;

namespace Coral.Services.RemoteControl;

public static class PlaybackDevices
{
    /// <summary>The user's signed-in devices, as places to play: the most recently seen first.</summary>
    public static async Task<List<KnownPlaybackDevice>> Known(CoralDbContext context, Guid userId)
    {
        var devices = await context.Devices
            .Where(d => d.UserId == userId && d.TokenId != null)
            .OrderByDescending(d => d.LastSeenAt)
            .Select(d => new { d.Id, Name = d.CustomName ?? d.Name, d.Type, d.OS, d.LastSeenAt })
            .ToListAsync();
        return devices
            .Select(d => new KnownPlaybackDevice(d.Id, d.Name, KindOf(d.Type, d.OS),
                new DateTimeOffset(DateTime.SpecifyKind(d.LastSeenAt, DateTimeKind.Utc))))
            .ToList();
    }

    public static PlaybackDeviceKind KindOf(DeviceType type, OS os) => type switch
    {
        DeviceType.Web => PlaybackDeviceKind.Web,
        DeviceType.Electron => PlaybackDeviceKind.Desktop,
        _ => os is OS.iOS or OS.Android ? PlaybackDeviceKind.Phone : PlaybackDeviceKind.Desktop,
    };
}
