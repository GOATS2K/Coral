namespace Coral.Services.Delivery;

public enum DeliveryMode
{
    /// <summary>HLS with fragmented MP4 segments.</summary>
    HlsFmp4,
    /// <summary>HLS with MPEG-TS segments (MP3 and AAC only).</summary>
    HlsTs,
    /// <summary>A single progressive file.</summary>
    Original,
}

public enum QualityMode
{
    /// <summary>Lossless sources stay lossless; PCM (WAV/AIFF) becomes FLAC with the same samples.</summary>
    Lossless,
    /// <summary>The stored audio, untouched.</summary>
    Original,
    /// <summary>AAC at a bitrate. Lossless sources only; lossy sources are never re-encoded.</summary>
    Aac,
}

public record DeliveryOptions(
    DeliveryMode Delivery,
    IReadOnlySet<string>? Codecs,
    QualityMode Quality,
    int? AacBitrate);

/// <param name="Delivery">How the audio is delivered.</param>
/// <param name="SourceCodec">The stored codec (pcm for any PCM variant).</param>
/// <param name="Codec">The codec the client receives.</param>
/// <param name="Bitrate">AAC bitrate in kbps when the server encodes AAC.</param>
/// <param name="Transcoded">Whether the server re-encodes the audio.</param>
public record DeliveryPlan(
    DeliveryMode Delivery,
    string SourceCodec,
    string Codec,
    int? Bitrate,
    bool Transcoded);

/// <summary>Either a plan, or the reason the request can't be met.</summary>
public record DeliveryResolution(DeliveryPlan? Plan, string? Error);

public record DeliveryOptionsParseResult(DeliveryOptions? Options, string? Error);

/// <summary>
/// Decides what a client receives for a track. The rules:
/// lossy audio is never re-encoded, and the client gets a codec it said it can decode
/// (or, when it said nothing, whatever the delivery container carries).
/// </summary>
public static class DeliveryResolver
{
    public const int MinAacBitrate = 32;
    public const int MaxAacBitrate = 320;

    public static readonly IReadOnlySet<string> LosslessCodecs =
        new HashSet<string> { "flac", "alac", "pcm", "wavpack", "ape", "dsd", "wmalossless" };
    public static readonly IReadOnlySet<string> KnownCodecs =
        new HashSet<string> { "flac", "alac", "pcm", "aac", "mp3", "opus", "vorbis" };

    private static readonly IReadOnlySet<string> Fmp4Codecs = new HashSet<string> { "flac", "alac", "aac", "mp3", "opus" };
    private static readonly IReadOnlySet<string> TsCodecs = new HashSet<string> { "aac", "mp3" };

    /// <summary>Parses the query parameters. Missing values take the defaults for streams or downloads.</summary>
    public static DeliveryOptionsParseResult Parse(string? delivery, string? codecs, string? quality, bool isDownload)
    {
        DeliveryMode deliveryMode;
        switch (delivery?.Trim().ToLowerInvariant())
        {
            case null or "":
                deliveryMode = isDownload ? DeliveryMode.Original : DeliveryMode.HlsFmp4;
                break;
            case "hls:fmp4":
                deliveryMode = DeliveryMode.HlsFmp4;
                break;
            case "hls:ts":
                deliveryMode = DeliveryMode.HlsTs;
                break;
            case "original":
                deliveryMode = DeliveryMode.Original;
                break;
            default:
                return new DeliveryOptionsParseResult(null,
                    $"Unknown delivery '{delivery}'. Use hls:fmp4, hls:ts or original.");
        }

        HashSet<string>? codecSet = null;
        if (!string.IsNullOrWhiteSpace(codecs))
        {
            codecSet = codecs.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(c => c.ToLowerInvariant())
                .ToHashSet();
            var unknown = codecSet.Where(c => !KnownCodecs.Contains(c)).ToList();
            if (unknown.Count > 0)
            {
                return new DeliveryOptionsParseResult(null,
                    $"Unknown codecs: {string.Join(", ", unknown)}. Known codecs: {string.Join(", ", KnownCodecs)}.");
            }
        }

        var qualityValue = quality?.Trim().ToLowerInvariant();
        QualityMode qualityMode;
        int? bitrate = null;
        if (string.IsNullOrEmpty(qualityValue) || qualityValue == "lossless")
        {
            qualityMode = QualityMode.Lossless;
        }
        else if (qualityValue == "original")
        {
            qualityMode = QualityMode.Original;
        }
        else if (qualityValue.StartsWith("aac:")
                 && int.TryParse(qualityValue["aac:".Length..], out var parsedBitrate)
                 && parsedBitrate is >= MinAacBitrate and <= MaxAacBitrate)
        {
            qualityMode = QualityMode.Aac;
            bitrate = parsedBitrate;
        }
        else
        {
            return new DeliveryOptionsParseResult(null,
                $"Unknown quality '{quality}'. Use lossless, original or aac:<bitrate> ({MinAacBitrate}-{MaxAacBitrate} kbps).");
        }

        return new DeliveryOptionsParseResult(new DeliveryOptions(deliveryMode, codecSet, qualityMode, bitrate), null);
    }

    /// <summary>
    /// Maps an ffprobe codec name to a codec token (pcm_s16le → pcm, dsd_lsbf_planar → dsd, wmav2 → wma).
    /// Unknown codecs pass through.
    /// </summary>
    public static string NormalizeCodec(string ffprobeCodec)
    {
        var codec = ffprobeCodec.ToLowerInvariant();
        return codec switch
        {
            _ when codec.StartsWith("pcm_") => "pcm",
            _ when codec.StartsWith("dsd_") => "dsd",
            "dst" => "dsd",   // DSD with lossless compression, in DFF files
            "wmav1" or "wmav2" or "wmapro" or "wmavoice" => "wma",
            _ => codec,
        };
    }

    public static DeliveryResolution Resolve(string sourceCodec, DeliveryOptions options)
    {
        var isLossless = LosslessCodecs.Contains(sourceCodec);
        var delivery = options.Delivery;

        var candidates = (options.Quality, isLossless) switch
        {
            // the stored audio as it is
            (QualityMode.Original, _) => [sourceCodec],
            (QualityMode.Aac, true) => ["aac"],
            // PCM becomes FLAC; otherwise the source codec, then another lossless codec the client takes
            (_, true) => sourceCodec == "pcm"
                ? new[] { "flac", "alac" }
                : new[] { sourceCodec, "flac", "alac" }.Distinct().ToArray(),
            // lossy: as it is, never re-encoded
            (_, false) => new[] { sourceCodec },
        };

        foreach (var codec in candidates)
        {
            if (CanCarry(delivery, codec) && Accepts(options.Codecs, codec))
            {
                var transcoded = codec != sourceCodec;
                var bitrate = codec == "aac" && transcoded ? options.AacBitrate : null;
                return new DeliveryResolution(
                    new DeliveryPlan(delivery, sourceCodec, codec, bitrate, transcoded), null);
            }
        }

        return new DeliveryResolution(null, DescribeFailure(sourceCodec, isLossless, options));
    }

    private static bool CanCarry(DeliveryMode delivery, string codec) => delivery switch
    {
        DeliveryMode.HlsFmp4 => Fmp4Codecs.Contains(codec),
        DeliveryMode.HlsTs => TsCodecs.Contains(codec),
        _ => true,
    };

    private static bool Accepts(IReadOnlySet<string>? clientCodecs, string codec) =>
        clientCodecs == null || clientCodecs.Contains(codec);

    private static string DescribeFailure(string sourceCodec, bool isLossless, DeliveryOptions options)
    {
        if (options.Quality == QualityMode.Original)
        {
            return $"This app can’t play {sourceCodec} at original quality. Choose another quality.";
        }

        if (!isLossless)
        {
            return $"This app can’t play {sourceCodec} files.";
        }

        return options.Quality == QualityMode.Aac
            ? "This app can’t play AAC. Choose another quality."
            : "This app can’t play lossless audio. Choose an AAC quality.";
    }

    public static string FormatDelivery(DeliveryMode delivery) => delivery switch
    {
        DeliveryMode.HlsFmp4 => "hls:fmp4",
        DeliveryMode.HlsTs => "hls:ts",
        _ => "original",
    };

    public static string FormatQuality(DeliveryOptions options) => options.Quality switch
    {
        QualityMode.Original => "original",
        QualityMode.Aac => $"aac:{options.AacBitrate}",
        _ => "lossless",
    };
}
