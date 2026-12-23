using System.Text;

namespace Coral.Services.Tests;

/// <summary>Writes a silent stereo DSD64 file (.dsf). FFmpeg reads DSD but can't write it.</summary>
internal static class DsfFile
{
    private const int SampleRate = 2_822_400;
    private const int BlockSize = 4096;   // per channel, fixed by the format
    private const int Channels = 2;

    public static void Write(string path, int seconds)
    {
        var blocks = (int)Math.Ceiling(SampleRate / 8.0 * seconds / BlockSize);
        var data = new byte[blocks * BlockSize * Channels];
        Array.Fill(data, (byte)0x69);   // DSD's silence pattern

        using var writer = new BinaryWriter(File.Create(path));
        writer.Write(Encoding.ASCII.GetBytes("DSD "));
        writer.Write(28L);
        writer.Write(28L + 52 + 12 + data.Length);   // the whole file
        writer.Write(0L);                            // no tags

        writer.Write(Encoding.ASCII.GetBytes("fmt "));
        writer.Write(52L);
        writer.Write(1);                             // format version
        writer.Write(0);                             // DSD raw
        writer.Write(2);                             // stereo
        writer.Write(Channels);
        writer.Write(SampleRate);
        writer.Write(1);                             // bits per sample
        writer.Write((long)SampleRate * seconds);    // samples per channel
        writer.Write(BlockSize);
        writer.Write(0);

        writer.Write(Encoding.ASCII.GetBytes("data"));
        writer.Write(12L + data.Length);
        writer.Write(data);
    }
}
