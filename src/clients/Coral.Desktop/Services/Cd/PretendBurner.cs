#if DEBUG
namespace Coral.Desktop.Services.Cd;

/// <summary>For trying the window without a disc: a burn of 40 seconds that writes nothing.</summary>
internal sealed class PretendBurner : ICdBurner
{
    public IReadOnlyList<CdDrive> Look() => [new CdDrive("pretend", "Pretend burner (X:)", CdDisc.Blank, [750, 1200, 1800])];
    public void Burn(CdDrive drive, string image, int sectors, int speed, Action<double> progress) => Pass(40, progress);
    public void Check(CdDrive drive, IReadOnlyList<string> tracks, Action<double> progress) => Pass(8, progress);
    public void Eject(CdDrive drive) { }

    private static void Pass(int seconds, Action<double> progress)
    {
        for (var i = 0; i <= seconds * 10; i++)
        {
            progress(i / (seconds * 10.0));
            Thread.Sleep(100);
        }
    }
}
#endif
