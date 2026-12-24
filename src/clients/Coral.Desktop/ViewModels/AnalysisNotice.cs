using Coral.Desktop.Api;
using Coral.Desktop.Services;

namespace Coral.Desktop.ViewModels;

/// <summary>Whether the card shows, and whether it has appeared from now on.</summary>
public sealed record AnalysisNoticeResult(bool Show, bool Shown);

/// <summary>
/// Home's card for the first sound analysis: when it shows. The same rule as Coral.Web's lib/analysisNotice.ts.
/// <list type="bullet">
/// <item>It appears for a first analysis: analysis runs, at least 100 tracks wait, and fewer are analysed than wait. A
/// few new tracks, or a new folder on a big library, don't bring it up.</item>
/// <item>Once it appeared (the device keeps that), it stays while tracks remain, also through the short pauses of a first
/// scan. It goes after a minute without analysis, when nothing remains (that also forgets it appeared), or when it is
/// closed, which is for good.</item>
/// </list>
/// </summary>
public static class AnalysisNotice
{
    /// <summary>Tracks that must wait before the card appears.</summary>
    public const int MinWaiting = 100;

    /// <summary>How long analysis may pause before the card goes.</summary>
    public static readonly TimeSpan StopAfter = TimeSpan.FromMinutes(1);

    public static AnalysisNoticeResult Decide(SoundAnalysisStatusDto status, AnalysisNoticeState state, TimeSpan idle)
    {
        if (status.RemainingTracks <= 0 || status.TotalTracks <= 0) return new(false, false);
        var first = status.Analysing && status.RemainingTracks >= MinWaiting && status.AnalysedTracks < status.RemainingTracks;
        var shown = state.Shown || first;
        return new(shown && !state.Closed && idle < StopAfter, shown);
    }

    /// <summary>"About 2 h 45 min left", or null until the server knows the speed.</summary>
    public static string? TimeLeft(SoundAnalysisStatusDto status) =>
        status.SecondsLeft is { } s ? $"About {ModelExtensions.Length(s)} left" : null;
}
