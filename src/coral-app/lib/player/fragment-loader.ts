import { fetchStreamTrack, fetchTranscodeTrack } from '@/lib/client/components';
import M3U8Parser from '@/lib/vendor/hls.js/src/loader/m3u8-parser';
import type { LevelDetails } from '@/lib/vendor/hls.js/src/loader/level-details';
import type { StreamDto } from '@/lib/client/schemas';

export interface StreamInfo {
  codec: string;
  playlistUrl: string;
  levelDetails: LevelDetails;
  mediaUrl: string;
  duration: number;
}

/**
 * FragmentLoader
 *
 * Handles fetching audio fragment data.
 * Responsibilities:
 * - Fetching stream info from API
 * - Parsing M3U8 playlists
 * - Fetching byte ranges for fMP4 segments
 */
export class FragmentLoader {
  private readonly maxRetries = 3;
  private readonly baseRetryDelayMs = 500;

  /**
   * Fetch with exponential backoff retry logic
   */
  private async fetchWithRetry(
    fetchFn: () => Promise<Response>
  ): Promise<Response> {
    let lastError: Error | null = null;

    for (let attempt = 0; attempt <= this.maxRetries; attempt++) {
      try {
        const response = await fetchFn();
        if (response.ok || response.status === 206) {
          return response;
        }
        throw new Error(`HTTP ${response.status}`);
      } catch (error) {
        lastError = error as Error;
        if (attempt < this.maxRetries) {
          const delay = this.baseRetryDelayMs * Math.pow(2, attempt);
          await new Promise(r => setTimeout(r, delay));
        }
      }
    }

    throw lastError;
  }

  /**
   * Fetch stream information for a track from the API.
   * Tries remuxing first, falls back to 256kbps AAC transcode on error.
   * @param trackId - The track ID to fetch stream info for
   * @param options.targetCodec - If provided and remux codec differs, forces AAC transcode.
   *                              Used for browsers that don't support SourceBuffer.changeType().
   * @param options.forceAAC - If true, skip remux and go directly to AAC transcode.
   *                           Used when browser rejects the remuxed codec.
   */
  async fetchStreamInfo(trackId: string, options?: { targetCodec?: string; forceAAC?: boolean }): Promise<StreamInfo> {
    const { targetCodec, forceAAC } = options ?? {};
    let streamData: StreamDto;
    let usedFallback = false;

    // If forceAAC is set, skip remux entirely
    if (forceAAC) {
      console.info('[HLS] Forcing AAC transcode as requested');
      streamData = await fetchTranscodeTrack({
        pathParams: { trackId },
        queryParams: { bitrate: 256 }
      });
      usedFallback = true;
    } else {
      try {
        // Try remuxing first (preserves original quality)
        streamData = await fetchStreamTrack({ pathParams: { trackId } });

        // If targetCodec is specified and differs from remux codec, force AAC transcode
        // This is used for browsers that don't support SourceBuffer.changeType()
        const remuxCodec = streamData.transcodeInfo?.codec?.toLowerCase();
        if (targetCodec && remuxCodec && remuxCodec !== targetCodec.toLowerCase()) {
          console.info(`[HLS] Codec mismatch (${remuxCodec} vs ${targetCodec}), forcing AAC transcode for compatibility`);
          streamData = await fetchTranscodeTrack({
            pathParams: { trackId },
            queryParams: { bitrate: 256 }
          });
          usedFallback = true;
        }
      } catch (error) {
        // Fall back to 256kbps AAC transcode on any error (including 500 from unsupported formats)
        console.info('[HLS] Remux failed, falling back to 256kbps AAC transcode:', error);
        streamData = await fetchTranscodeTrack({
          pathParams: { trackId },
          queryParams: { bitrate: 256 }
        });
        usedFallback = true;
      }
    }

    // For AAC transcode, codec may not be returned - default to 'aac'
    const codec = streamData.transcodeInfo?.codec || (usedFallback ? 'aac' : null);

    if (!codec) {
      throw new Error('Codec information not available from API');
    }

    const playlistUrl = streamData.link;
    const levelDetails = await this.fetchAndParsePlaylist(playlistUrl);
    const mediaUrl = levelDetails.fragments[0]?.url || '';

    const duration = levelDetails.fragments.reduce((total, fragment) => {
      return total + fragment.duration;
    }, 0);

    // Log parsed playlist details
    console.info('[HLS] Parsed playlist:', {
      live: levelDetails.live,
      fragments: levelDetails.fragments.length,
      totalDuration: levelDetails.totalduration?.toFixed(2),
      type: levelDetails.type,
      endSN: levelDetails.endSN,
      startSN: levelDetails.startSN,
      playlistUrl,
      usedFallback
    });

    return { codec, playlistUrl, levelDetails, mediaUrl, duration };
  }

  /**
   * Fetch and parse an M3U8 playlist
   */
  async fetchAndParsePlaylist(url: string): Promise<LevelDetails> {
    const response = await this.fetchWithRetry(() => fetch(url));

    const playlistText = await response.text();

    return M3U8Parser.parseLevelPlaylist(
      playlistText,
      url,
      0,
      'EVENT',
      0,
      null
    );
  }

  /**
   * Fetch a byte range from a media URL
   */
  async fetchByteRange(url: string, start: number, length: number): Promise<ArrayBuffer> {
    const end = start + length - 1;
    const response = await this.fetchWithRetry(() =>
      fetch(url, {
        headers: {
          'Range': `bytes=${start}-${end}`,
        },
      })
    );

    return await response.arrayBuffer();
  }

  /**
   * Fetch init segment data
   */
  async fetchInitSegment(mediaUrl: string, byteRangeEnd: number, codec: string): Promise<ArrayBuffer> {
    return await this.fetchByteRange(mediaUrl, 0, byteRangeEnd);
  }

  /**
   * Fetch and process a fragment
   */
  async fetchFragment(
    fragmentUrl: string,
    byteRangeStart: number,
    byteRangeEnd: number,
    codec: string
  ): Promise<ArrayBuffer> {
    const size = byteRangeEnd - byteRangeStart;
    return await this.fetchByteRange(fragmentUrl, byteRangeStart, size);
  }
}
