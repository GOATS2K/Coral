import { fetchStreamTrack } from '@/lib/client/components';
import M3U8Parser from '@/lib/vendor/hls.js/src/loader/m3u8-parser';
import type { LevelDetails } from '@/lib/vendor/hls.js/src/loader/level-details';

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
   * Fetch stream information for a track from the API
   */
  async fetchStreamInfo(trackId: string): Promise<StreamInfo> {
    const streamData = await fetchStreamTrack({ pathParams: { trackId } });
    const codec = streamData.transcodeInfo?.codec;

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
      playlistUrl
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
