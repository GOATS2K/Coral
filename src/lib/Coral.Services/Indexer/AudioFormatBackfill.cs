using Coral.Database;
using Coral.Database.Models;
using Coral.Services.Delivery;
using Coral.Services.Helpers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Coral.Services.Indexer;

public interface IAudioFormatBackfill
{
    /// <summary>Fills the codec and format of every file that has no codec yet. Returns how many it filled.</summary>
    Task<int> Run(CancellationToken cancellationToken);
}

/// <summary>
/// Files indexed before ATL 7.22 have no codec, and their MP4 files have no bit depth (ATL 7.3 read neither).
/// This reads each such file again: the codec comes from ATL when it can tell (see AtlCodec), else from ffprobe;
/// the format (bitrate, sample rate, bit depth, channels) from ATL. Files ffprobe can't read keep a null codec
/// and are tried again on the next run.
/// </summary>
public class AudioFormatBackfill : IAudioFormatBackfill
{
    private const int BatchSize = 200;

    private readonly CoralDbContext _context;
    private readonly ILogger<AudioFormatBackfill> _logger;

    public AudioFormatBackfill(CoralDbContext context, ILogger<AudioFormatBackfill> logger)
    {
        _context = context;
        _logger = logger;
    }

    private record FormatKey(string Codec, int Bitrate, double SampleRate, int? BitDepth, int? Channels);

    public async Task<int> Run(CancellationToken cancellationToken)
    {
        var ids = await _context.AudioFiles
            .Where(af => af.Codec == null)
            .Select(af => af.Id)
            .ToListAsync(cancellationToken);
        if (ids.Count == 0)
        {
            return 0;
        }

        _logger.LogInformation("Reading the audio format of {Count} files", ids.Count);
        var formats = (await _context.AudioMetadata.ToListAsync(cancellationToken))
            .GroupBy(Key)
            .ToDictionary(g => g.Key, g => g.First().Id);

        var filled = 0;
        foreach (var batchIds in ids.Chunk(BatchSize))
        {
            var batch = await _context.AudioFiles
                .Where(af => batchIds.Contains(af.Id))
                .ToListAsync(cancellationToken);

            foreach (var audioFile in batch)
            {
                if (await Fill(audioFile, formats))
                {
                    filled++;
                }
            }

            await _context.SaveChangesAsync(cancellationToken);
            _context.ChangeTracker.Clear();
            _logger.LogInformation("Audio formats: {Done} of {Count} files read", filled, ids.Count);
        }

        return filled;
    }

    private async Task<bool> Fill(AudioFile audioFile, Dictionary<FormatKey, Guid> formats)
    {
        if (!File.Exists(audioFile.FilePath))
        {
            return false;
        }

        ATL.Track atlTrack;
        try
        {
            atlTrack = new ATL.Track(audioFile.FilePath);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Couldn't read {Path}", audioFile.FilePath);
            return false;
        }

        var codec = AtlCodec.From(atlTrack) ?? await ProbeCodec(audioFile.FilePath);
        if (codec == null)
        {
            return false;
        }

        var metadata = new AudioMetadata
        {
            Id = Guid.NewGuid(),
            Codec = atlTrack.AudioFormat.ShortName,
            Bitrate = atlTrack.Bitrate,
            SampleRate = atlTrack.SampleRate,
            Channels = atlTrack.ChannelsArrangement?.NbChannels,
            BitDepth = atlTrack.BitDepth != -1 ? atlTrack.BitDepth : null,
            CreatedAt = DateTime.UtcNow
        };
        var key = Key(metadata);
        if (!formats.TryGetValue(key, out var metadataId))
        {
            _context.AudioMetadata.Add(metadata);
            metadataId = metadata.Id;
            formats[key] = metadataId;
        }

        audioFile.Codec = codec;
        audioFile.AudioMetadataId = metadataId;
        return true;
    }

    private async Task<string?> ProbeCodec(string path)
    {
        var probe = await Ffprobe.GetAudioMetadata(path, _logger);
        var codecName = probe?.Streams.FirstOrDefault(s => s.CodecType == "audio")?.CodecName;
        return string.IsNullOrEmpty(codecName) ? null : DeliveryResolver.NormalizeCodec(codecName);
    }

    private static FormatKey Key(AudioMetadata m) => new(m.Codec, m.Bitrate, m.SampleRate, m.BitDepth, m.Channels);
}
