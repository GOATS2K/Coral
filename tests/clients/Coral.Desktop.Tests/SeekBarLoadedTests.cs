using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Coral.Desktop.Playback;
using Coral.Desktop.Views.Controls;

namespace Coral.Desktop.Tests;

/// <summary>The quiet fill on the seek bar: how much of the track has loaded. The JSON is what mpv sends.</summary>
[Collection(nameof(Snapshots))]
public class SeekBarLoadedTests
{
    [AvaloniaFact]
    public async Task TheSeekBarShowsTheLoadedPartAroundThePosition()
    {
        var ui = await ViewShell.Create();
        var file = Make.Track("On this computer", seconds: 200);
        ui.Player.LocalFile = id => id == file.Id ? Path.Combine(TestTemp.Root, "here.flac") : null;
        ui.Shell.Play([Make.Track("Need U", seconds: 200), Make.Track("Next", seconds: 100), file], 0, null);
        var window = ui.Window(1280, 860);
        try
        {
            var bar = window.GetVisualDescendants().OfType<Bar>().Single(b => b.Name == "SeekBar");

            // The last file's, before mpv has opened this one.
            Loaded("""{"start":0,"end":150}""");
            Assert.Null(bar.LoadedPart);

            ui.Player.Handle(new EngineEvent.FileLoaded());
            Loaded("""{"start":-0.025,"end":50}""");
            Assert.Equal(new LoadedRange(0, 0.25), bar.LoadedPart);

            // A jump ahead: the old part stays until something has loaded there. mpv puts the newest range first.
            ui.Player.Seek(100);
            Assert.Equal(new LoadedRange(0, 0.25), bar.LoadedPart);
            Loaded("""{"start":100,"end":190},{"start":0,"end":50}""", toEnd: true);
            Assert.Equal(new LoadedRange(0.5, 1), bar.LoadedPart);

            // Back into a part it has: at once, mpv may have nothing new to say.
            ui.Player.Seek(20);
            Assert.Equal(new LoadedRange(0, 0.25), bar.LoadedPart);

            // The next track's part can come before mpv says that it is on.
            ui.Player.Seek(199);
            ui.Player.Handle(new EngineEvent.TimePos(199));
            ui.Player.Handle(new EngineEvent.EndFile(null));
            Loaded("""{"start":0,"end":30}""");
            ui.Player.Handle(new EngineEvent.PlaylistPos(1));
            Assert.Equal(new LoadedRange(0, 0.3), bar.LoadedPart);

            // A file on this computer is all there, whatever mpv has read.
            ui.Player.Jump(2);
            ui.Player.Handle(new EngineEvent.FileLoaded());
            Loaded("""{"start":0,"end":10}""");
            Assert.Equal(new LoadedRange(0, 1), bar.LoadedPart);

            // Another device plays.
            var state = ui.Player.Snapshot()!;
            ui.Player.Remote = _ => { };
            ui.Player.Mirror(state);
            Assert.Null(bar.LoadedPart);
        }
        finally
        {
            window.Close();
        }

        void Loaded(string ranges, bool toEnd = false) => ui.Player.Handle(CachedRanges.Read(
            $$"""{"cache-duration":1.5,"eof":false,"eof-cached":{{(toEnd ? "true" : "false")}},"seekable-ranges":[{{ranges}}]}"""));
    }
}
