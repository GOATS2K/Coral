import type { LevelDetails } from '@/lib/vendor/hls.js/src/loader/level-details';
import { FragmentLoader } from './fragment-loader';

interface TrackInfo {
  trackId: string;
  mediaUrl: string;
  playlistUrl: string;
  levelDetails: LevelDetails | null;
  initSegment: ArrayBuffer | null;
  currentFragmentIndex: number;
  bufferStartTime: number;
  bufferEndTime: number;
  codec: string;
  isLoadingFragments: boolean;
}


type SourceBufferOp =
  | { kind: 'append'; data: ArrayBuffer; track: TrackInfo }
  | { kind: 'offset'; value: number }
  | { kind: 'codec'; mimeType: string };

export class MSEAudioLoader {
  private audioElement: HTMLAudioElement;
  private mediaSource: MediaSource | null = null;
  private sourceBuffer: SourceBuffer | null = null;
  private tracks: Map<string, TrackInfo> = new Map();
  private currentTrackId: string | null = null;
  private isAppending: boolean = false;
  /** Every SourceBuffer change (append, timestampOffset, changeType) goes through this one queue, so none runs while another is updating. */
  private appendQueue: SourceBufferOp[] = [];
  private bufferAheadTarget = 20; // Keep 20 seconds buffered ahead
  private bufferBehindLimit = 30; // Remove data older than 30 seconds
  private nextBufferStartTime = 0; // Track where the next track should start in buffer timeline
  private fragmentLoader: FragmentLoader;
  private pendingSeekTime: number | null = null; // Track pending seek position for transcoding tracks
  private currentSourceBufferCodec: string | null = null; // Track current SourceBuffer codec for changeType()

  // Stall recovery
  private stallRecoveryTimer: ReturnType<typeof setInterval> | null = null;
  private stallRecoveryAttempts = 0;
  private readonly maxStallRecoveryAttempts = 10;
  private readonly stallRecoveryIntervalMs = 1000;

  constructor() {
    this.audioElement = new Audio();
    this.fragmentLoader = new FragmentLoader();
    this.setupAudioEventListeners();
  }

  private setupAudioEventListeners() {
    // Monitor playback to trigger progressive loading
    this.audioElement.addEventListener('timeupdate', () => {
      this.checkBufferAndLoad();
    });

    // Also check buffer after seeking completes
    this.audioElement.addEventListener('seeked', () => {
      this.checkBufferAndLoad();
    });

    // Handle buffer underrun - start recovery
    this.audioElement.addEventListener('waiting', () => {
      console.info(`[MSE] Buffer underrun at ${this.audioElement.currentTime.toFixed(2)}s`);
      this.startStallRecovery();
    });

    this.audioElement.addEventListener('stalled', () => {
      console.info(`[MSE] Stalled at ${this.audioElement.currentTime.toFixed(2)}s`);
      this.startStallRecovery();
    });

    // Stop recovery when playback resumes
    this.audioElement.addEventListener('canplay', () => {
      this.stopStallRecovery();
    });

    this.audioElement.addEventListener('playing', () => {
      this.stopStallRecovery();
    });
  }

  private startStallRecovery(): void {
    if (this.stallRecoveryTimer) return;

    this.stallRecoveryAttempts = 0;
    this.stallRecoveryTimer = setInterval(() => {
      this.attemptStallRecovery();
    }, this.stallRecoveryIntervalMs);
  }

  private stopStallRecovery(): void {
    if (!this.stallRecoveryTimer) return;

    clearInterval(this.stallRecoveryTimer);
    this.stallRecoveryTimer = null;
    this.stallRecoveryAttempts = 0;
  }

  private async attemptStallRecovery(): Promise<void> {
    this.stallRecoveryAttempts++;

    if (this.stallRecoveryAttempts > this.maxStallRecoveryAttempts) {
      console.warn('[MSE] Stall recovery failed after max attempts');
      this.stopStallRecovery();
      return;
    }

    await this.checkBufferAndLoad();
  }

  private supportsChangeType(): boolean {
    return typeof SourceBuffer !== 'undefined'
      && 'changeType' in SourceBuffer.prototype;
  }

  private async changeSourceBufferCodec(newMimeType: string): Promise<void> {
    if (!this.sourceBuffer) return;

    await this.enqueueSourceBufferOp({ kind: 'codec', mimeType: newMimeType });
  }

  async initialize(trackId: string): Promise<void> {
    let { codec, levelDetails, mediaUrl, playlistUrl, duration: trackDuration } = await this.fragmentLoader.fetchStreamInfo(trackId);

    // Get MIME type for codec - may be null if codec is unknown
    let mimeType = this.tryGetCodecMimeType(codec);

    // If codec is unsupported by browser or unknown, fall back to AAC transcode
    if (!mimeType || !MediaSource.isTypeSupported(mimeType)) {
      console.info(`[MSE] Codec '${codec}' not supported, falling back to AAC transcode`);
      const fallback = await this.fragmentLoader.fetchStreamInfo(trackId, { forceAAC: true });
      codec = fallback.codec;
      levelDetails = fallback.levelDetails;
      mediaUrl = fallback.mediaUrl;
      playlistUrl = fallback.playlistUrl;
      trackDuration = fallback.duration;
      mimeType = this.getCodecMimeType(codec);
    }

    // Store track info
    this.tracks.set(trackId, {
      trackId,
      mediaUrl,
      playlistUrl,
      levelDetails,
      initSegment: null,
      currentFragmentIndex: 0,
      bufferStartTime: this.nextBufferStartTime,
      bufferEndTime: this.nextBufferStartTime + trackDuration,
      codec,
      isLoadingFragments: false,
    });

    this.currentTrackId = trackId;
    this.nextBufferStartTime += trackDuration;

    // Create MediaSource
    this.mediaSource = new MediaSource();
    this.audioElement.src = URL.createObjectURL(this.mediaSource);

    // Wait for MediaSource to open
    await new Promise<void>((resolve, reject) => {
      if (!this.mediaSource) {
        reject(new Error('MediaSource is null'));
        return;
      }

      this.mediaSource.addEventListener('sourceopen', () => {
        resolve();
      }, { once: true });

      this.mediaSource.addEventListener('error', (e) => {
        console.error('[MSE] ❌ MediaSource error:', e);
        reject(new Error('MediaSource failed to open'));
      }, { once: true });
    });

    // Create SourceBuffer with dynamic codec
    this.sourceBuffer = this.mediaSource!.addSourceBuffer(mimeType);
    this.currentSourceBufferCodec = codec;

    // Use 'segments' mode to preserve timestamps from fMP4 container
    this.sourceBuffer.mode = 'segments';

    // Load init segment
    await this.loadInitSegment(trackId);

    // Load first fragment only - start playback quickly, let checkBufferAndLoad() handle the rest
    await this.loadFragments(trackId, 1);
  }

  async appendTrack(trackId: string): Promise<void> {
    // If changeType() is not supported and we have a current codec, force same codec to avoid mismatch
    const targetCodec = !this.supportsChangeType() ? this.currentSourceBufferCodec : undefined;
    let { codec, levelDetails, mediaUrl, playlistUrl, duration: trackDuration } = await this.fragmentLoader.fetchStreamInfo(
      trackId,
      targetCodec ? { targetCodec } : undefined
    );

    // Check if codec is supported, fall back to AAC if not
    const mimeType = this.tryGetCodecMimeType(codec);
    if (!mimeType || !MediaSource.isTypeSupported(mimeType)) {
      console.info(`[MSE] Codec '${codec}' not supported for queued track, falling back to AAC transcode`);
      const fallback = await this.fragmentLoader.fetchStreamInfo(trackId, { forceAAC: true });
      codec = fallback.codec;
      levelDetails = fallback.levelDetails;
      mediaUrl = fallback.mediaUrl;
      playlistUrl = fallback.playlistUrl;
      trackDuration = fallback.duration;
    }

    this.tracks.set(trackId, {
      trackId,
      mediaUrl,
      playlistUrl,
      levelDetails,
      initSegment: null,
      currentFragmentIndex: 0,
      bufferStartTime: this.nextBufferStartTime,
      bufferEndTime: this.nextBufferStartTime + trackDuration,
      codec,
      isLoadingFragments: false,
    });

    this.nextBufferStartTime += trackDuration;
  }

  private async loadInitSegment(trackId: string): Promise<void> {
    const trackInfo = this.tracks.get(trackId);
    if (!trackInfo || !trackInfo.levelDetails) return;

    const firstFragment = trackInfo.levelDetails.fragments[0];
    if (!firstFragment) return;

    // Check if we have an init segment reference (individual file mode)
    // or byte range mode (single file with byte ranges)
    const initSegment = firstFragment.initSegment;
    if (initSegment?.url) {
      // Individual file mode: fetch init.mp4 directly
      trackInfo.initSegment = await this.fragmentLoader.fetchUrl(initSegment.url);
    } else {
      // Byte range mode: init segment is at the start of the media file
      const initSegmentEnd = firstFragment.byteRangeStartOffset;
      if (!initSegmentEnd) {
        throw new Error('Init segment not found (no initSegment URL or byte range)');
      }
      trackInfo.initSegment = await this.fragmentLoader.fetchByteRange(
        trackInfo.mediaUrl,
        0,
        initSegmentEnd
      );
    }

    // Handle codec change for queued tracks with different codec
    if (this.currentSourceBufferCodec && this.currentSourceBufferCodec !== trackInfo.codec) {
      if (this.supportsChangeType()) {
        await this.changeSourceBufferCodec(this.getCodecMimeType(trackInfo.codec));
        this.currentSourceBufferCodec = trackInfo.codec;
      }
      // If changeType() is not supported, the fallback should have been triggered in appendTrack()
    }

    // Set timestamp offset for gapless playback
    // This offsets the entire track's timestamps to the correct position in the buffer timeline
    if (this.sourceBuffer) {
      await this.setTimestampOffset(trackInfo.bufferStartTime);
    }

    // Init segment is stored but will be concatenated with the first fragment
  }

  private async loadFragments(trackId: string, count: number): Promise<void> {
    const trackInfo = this.tracks.get(trackId);
    if (!trackInfo?.levelDetails) return;
    if (trackInfo.isLoadingFragments) return;

    const startIndex = trackInfo.currentFragmentIndex;
    const fragments = trackInfo.levelDetails.fragments;

    if (startIndex >= fragments.length) {
      return;
    }

    const endIndex = Math.min(startIndex + count, fragments.length);

    trackInfo.isLoadingFragments = true;
    const originalIndex = trackInfo.currentFragmentIndex;
    trackInfo.currentFragmentIndex = endIndex;

    try {
      await this.loadFragmentRange(trackInfo, fragments, startIndex, endIndex);
    } catch (error) {
      console.error('[MSE] Error loading fragments:', error);
      trackInfo.currentFragmentIndex = originalIndex;
    } finally {
      trackInfo.isLoadingFragments = false;
    }
  }

  private async loadFragmentRange(
    trackInfo: TrackInfo,
    fragments: any[],
    startIndex: number,
    endIndex: number
  ): Promise<void> {
    for (let i = startIndex; i < endIndex; i++) {
      const fragment = fragments[i];

      let fragmentData: ArrayBuffer;

      // Check if fragment has byte range info (single file mode) or individual URL
      const start = fragment.byteRangeStartOffset;
      const end = fragment.byteRangeEndOffset;

      if (start !== undefined && end !== undefined) {
        // Byte range mode: fetch from single media file
        const size = end - start;
        fragmentData = await this.fragmentLoader.fetchByteRange(
          trackInfo.mediaUrl,
          start,
          size
        );
      } else {
        // Individual file mode: fetch the fragment's URL directly
        fragmentData = await this.fragmentLoader.fetchUrl(fragment.url);
      }

      // For the very first fragment of this track, concatenate init segment
      if (i === 0 && trackInfo.initSegment) {
        const combined = this.concatenateBuffers(trackInfo.initSegment, fragmentData);
        await this.appendToSourceBuffer(combined, trackInfo);
      } else {
        // For subsequent fragments, append directly
        await this.appendToSourceBuffer(fragmentData, trackInfo);
      }
    }
  }

  private concatenateBuffers(buffer1: ArrayBuffer, buffer2: ArrayBuffer): ArrayBuffer {
    const combined = new Uint8Array(buffer1.byteLength + buffer2.byteLength);
    combined.set(new Uint8Array(buffer1), 0);
    combined.set(new Uint8Array(buffer2), buffer1.byteLength);
    return combined.buffer;
  }

  async checkBufferAndLoad(): Promise<void> {
    if (!this.sourceBuffer || !this.currentTrackId) return;

    const currentTime = this.audioElement.currentTime;

    // Remove old buffer first to free up quota
    this.removeOldBuffer(currentTime);

    // Clean up buffer ranges that are far from current position
    await this.cleanUpDistantBuffers(currentTime);

    const buffered = this.sourceBuffer.buffered;

    // Calculate buffered ahead
    let bufferedAhead = 0;
    let inBufferedRange = false;
    for (let i = 0; i < buffered.length; i++) {
      const start = buffered.start(i);
      const end = buffered.end(i);
      if (currentTime >= start && currentTime <= end) {
        bufferedAhead = end - currentTime;
        inBufferedRange = true;
        break;
      }
    }

    // Only load if buffer is getting low
    const needsData = !inBufferedRange || bufferedAhead < this.bufferAheadTarget;

    // Refresh playlist if track is still transcoding (always, regardless of needsData)
    await this.refreshPlaylistAndUpdateDuration(this.currentTrackId);

    const trackInfo = this.tracks.get(this.currentTrackId);
    if (!needsData) return;

    // Current track has fragments to load
    if (trackInfo?.levelDetails && trackInfo.currentFragmentIndex < trackInfo.levelDetails.fragments.length) {
      this.correctTimestampOffsetIfNeeded(trackInfo);
      await this.loadFragments(this.currentTrackId, 1);
      return;
    }

    // Current track fully loaded - check if we should load next track
    if (!trackInfo?.levelDetails?.live) {
      await this.maybeLoadNextTrack(currentTime);
    }
  }

  /**
   * Correct timestampOffset if it's pointing to a different track's timeline
   */
  private correctTimestampOffsetIfNeeded(trackInfo: TrackInfo): void {
    if (!this.sourceBuffer || !this.currentTrackId) return;

    const currentTrackEnd = trackInfo.bufferStartTime + this.getTrackDuration(this.currentTrackId);
    const offsetOutsideCurrentTrack = this.sourceBuffer.timestampOffset < trackInfo.bufferStartTime ||
                                       this.sourceBuffer.timestampOffset >= currentTrackEnd;

    if (offsetOutsideCurrentTrack) {
      void this.setTimestampOffset(trackInfo.bufferStartTime);
    }
  }

  /**
   * Load fragments for the next track if current track is near completion
   */
  private async maybeLoadNextTrack(currentTime: number): Promise<void> {
    const bufferInfo = this.getCurrentTrackBufferInfo();
    if (!bufferInfo) return;

    const timeUntilEnd = bufferInfo.bufferEndTime - currentTime;
    if (timeUntilEnd >= this.bufferAheadTarget) return;

    const nextTrackId = this.findNextQueuedTrack();
    if (!nextTrackId) return;

    const nextTrackInfo = this.tracks.get(nextTrackId);
    if (!nextTrackInfo || nextTrackInfo.currentFragmentIndex !== 0) return;

    await this.loadInitSegment(nextTrackId);
    await this.loadFragments(nextTrackId, 1);
  }

  private findNextQueuedTrack(): string | null {
    // Find the next track that has been queued (not the current one)
    for (const [trackId, trackInfo] of this.tracks) {
      if (trackId !== this.currentTrackId && trackInfo.currentFragmentIndex === 0) {
        return trackId;
      }
    }
    return null;
  }

  /**
   * Shift buffer times for all tracks queued after the given track
   * Used when a transcoding track's duration increases
   */
  private shiftQueuedTrackTimes(afterTrackId: string, delta: number): void {
    let foundCurrent = false;
    for (const [trackId, trackInfo] of this.tracks) {
      if (trackId === afterTrackId) {
        foundCurrent = true;
        continue;
      }
      if (foundCurrent) {
        trackInfo.bufferStartTime += delta;
        trackInfo.bufferEndTime += delta;
      }
    }
  }

  /**
   * Refresh playlist for a transcoding track and update duration
   * Single source of truth for playlist refresh + duration updates
   */
  private async refreshPlaylistAndUpdateDuration(trackId: string): Promise<void> {
    const trackInfo = this.tracks.get(trackId);
    if (!trackInfo?.levelDetails?.live) return;

    try {
      // Only refresh the playlist, don't re-fetch stream info (which triggers remux/transcode)
      const updatedLevelDetails = await this.fragmentLoader.fetchAndParsePlaylist(trackInfo.playlistUrl);

      const oldDuration = trackInfo.bufferEndTime - trackInfo.bufferStartTime;
      const newDuration = updatedLevelDetails.fragments.reduce((total, f) => total + f.duration, 0);

      if (newDuration > oldDuration) {
        const durationDelta = newDuration - oldDuration;
        trackInfo.bufferEndTime = trackInfo.bufferStartTime + newDuration;
        this.nextBufferStartTime += durationDelta;
        this.shiftQueuedTrackTimes(trackId, durationDelta);
      }

      trackInfo.levelDetails = updatedLevelDetails;
    } catch (error) {
      console.error('[MSE] Failed to refresh playlist:', error);
    }
  }

  private removeOldBuffer(currentTime: number): void {
    if (!this.sourceBuffer || this.sourceBuffer.updating) return;

    const buffered = this.sourceBuffer.buffered;
    for (let i = 0; i < buffered.length; i++) {
      const start = buffered.start(i);
      const end = buffered.end(i);

      if (end < currentTime - this.bufferBehindLimit) {
        try {
          this.sourceBuffer.remove(start, end);
        } catch {
          // Ignore errors
        }
        break;
      }
    }
  }

  /**
   * Clean up buffer ranges that are far from the current playback position
   * This helps prevent buffer quota issues when seeking
   */
  private async cleanUpDistantBuffers(currentTime: number): Promise<void> {
    if (!this.sourceBuffer || this.sourceBuffer.updating) return;

    const buffered = this.sourceBuffer.buffered;
    const maxBufferRange = 40; // Keep max 40 seconds around current position (tight limit due to ~50MB quota)

    for (let i = 0; i < buffered.length; i++) {
      const start = buffered.start(i);
      const end = buffered.end(i);

      // Remove ranges that are completely outside our buffer window
      if (end < currentTime - this.bufferBehindLimit || start > currentTime + maxBufferRange) {
        try {
          this.sourceBuffer.remove(start, end);
          // Wait for remove operation to complete before continuing
          await this.waitForUpdateEnd();
          // Can only remove one range at a time, exit after first removal
          return;
        } catch (error) {
          console.error('[MSE] Error during buffer removal:', error);
        }
      }
    }
  }

  /** Appends a fragment on its own track's timeline: concurrent loads of two tracks can finish in either order. */
  private async appendToSourceBuffer(data: ArrayBuffer, track: TrackInfo): Promise<void> {
    await this.enqueueSourceBufferOp({ kind: 'append', data, track });
  }

  private setTimestampOffset(value: number): Promise<void> {
    return this.enqueueSourceBufferOp({ kind: 'offset', value });
  }

  private async enqueueSourceBufferOp(op: SourceBufferOp): Promise<void> {
    this.appendQueue.push(op);

    if (!this.isAppending) {
      await this.processAppendQueue();
    }
  }

  private async processAppendQueue(): Promise<void> {
    if (this.isAppending || this.appendQueue.length === 0) return;

    this.isAppending = true;

    while (this.appendQueue.length > 0) {
      const op = this.appendQueue.shift()!;

      if (this.sourceBuffer?.updating) {
        await this.waitForUpdateEnd();
      }

      if (!this.sourceBuffer || this.mediaSource?.readyState !== 'open') {
        console.warn('[MSE] ⚠️  SourceBuffer not available, dropping data');
        continue;
      }

      try {
        if (op.kind === 'append') {
          if (this.sourceBuffer.timestampOffset !== op.track.bufferStartTime) {
            this.sourceBuffer.timestampOffset = op.track.bufferStartTime;
          }
          this.sourceBuffer.appendBuffer(op.data);
          await this.waitForUpdateEnd();
        } else if (op.kind === 'offset') {
          this.sourceBuffer.timestampOffset = op.value;
        } else {
          console.info(`[MSE] Changing SourceBuffer codec to: ${op.mimeType}`);
          this.sourceBuffer.changeType!(op.mimeType);
        }
      } catch (error) {
        console.error(`[MSE] Error applying SourceBuffer ${op.kind}:`, error);
      }
    }

    this.isAppending = false;
  }

  private waitForUpdateEnd(): Promise<void> {
    return new Promise((resolve) => {
      if (!this.sourceBuffer?.updating) {
        resolve();
        return;
      }

      this.sourceBuffer.addEventListener('updateend', () => {
        resolve();
      }, { once: true });
    });
  }

  private findFragmentIndexForTime(fragments: any[], relativeTime: number): number {
    if (fragments.length === 0) return 0;

    let cumulativeTime = 0;

    for (let i = 0; i < fragments.length; i++) {
      cumulativeTime += fragments[i].duration;
      if (cumulativeTime > relativeTime) {
        return i;
      }
    }

    // If we've gone through all fragments and haven't reached the target time,
    // calculate the fragment index based on average fragment duration
    const avgFragmentDuration = cumulativeTime / fragments.length;
    const additionalTime = relativeTime - cumulativeTime;
    const additionalFragments = Math.ceil(additionalTime / avgFragmentDuration);

    return fragments.length + additionalFragments - 1;
  }

  // Reset fragment index to match a seek position
  resetToPosition(absoluteTime: number): void {
    if (!this.currentTrackId) return;

    const trackInfo = this.tracks.get(this.currentTrackId);
    if (!trackInfo || !trackInfo.levelDetails) return;

    // Calculate relative time within the current track
    const relativeTime = absoluteTime - trackInfo.bufferStartTime;

    const newFragmentIndex = this.findFragmentIndexForTime(
      trackInfo.levelDetails.fragments,
      relativeTime
    );

    trackInfo.currentFragmentIndex = newFragmentIndex;
  }

  /**
   * Check if a seek position is beyond the currently available transcoded data
   */
  isSeekBeyondAvailable(absoluteTime: number): boolean {
    if (!this.currentTrackId) return false;

    const trackInfo = this.tracks.get(this.currentTrackId);
    if (!trackInfo?.levelDetails) return false;

    // Only relevant for transcoding (live) tracks
    if (!trackInfo.levelDetails.live) return false;

    const relativeTime = absoluteTime - trackInfo.bufferStartTime;
    const fragmentIndex = this.findFragmentIndexForTime(trackInfo.levelDetails.fragments, relativeTime);

    return fragmentIndex >= trackInfo.levelDetails.fragments.length;
  }

  /**
   * Wait for a seek position to become available by polling the playlist
   * Returns true when the fragment is available, false on timeout, cancellation, or if transcoding completes without the fragment
   */
  async waitForSeekFragment(absoluteTime: number, maxWaitMs: number = 30000): Promise<boolean> {
    if (!this.currentTrackId) return false;

    this.pendingSeekTime = absoluteTime;
    const startTime = Date.now();

    while (Date.now() - startTime < maxWaitMs) {
      // Check if this wait was cancelled (e.g., user seeked elsewhere)
      if (this.pendingSeekTime !== absoluteTime) {
        return false;
      }

      // Refresh the playlist to get new fragments
      await this.refreshPlaylistAndUpdateDuration(this.currentTrackId);

      const trackInfo = this.tracks.get(this.currentTrackId);
      if (!trackInfo?.levelDetails) {
        await new Promise(r => setTimeout(r, 500));
        continue;
      }

      const relativeTime = absoluteTime - trackInfo.bufferStartTime;
      const fragmentIndex = this.findFragmentIndexForTime(trackInfo.levelDetails.fragments, relativeTime);

      // Check if the target fragment now exists
      if (fragmentIndex < trackInfo.levelDetails.fragments.length) {
        this.pendingSeekTime = null;
        trackInfo.currentFragmentIndex = fragmentIndex;
        return true;
      }

      // If transcoding is complete and we still don't have the fragment, fail
      if (!trackInfo.levelDetails.live) {
        this.pendingSeekTime = null;
        return false;
      }

      await new Promise(r => setTimeout(r, 500));
    }

    this.pendingSeekTime = null;
    return false;
  }

  /**
   * Cancel any pending seek wait
   */
  cancelPendingSeek(): void {
    this.pendingSeekTime = null;
  }

  getAudioElement(): HTMLAudioElement {
    return this.audioElement;
  }

  /**
   * Get track duration from HLS playlist (sum of all fragment durations)
   */
  getTrackDuration(trackId: string): number {
    const trackInfo = this.tracks.get(trackId);
    if (!trackInfo || !trackInfo.levelDetails) return 0;

    // Sum all fragment durations from playlist
    return trackInfo.levelDetails.fragments.reduce((total, fragment) => {
      return total + fragment.duration;
    }, 0);
  }

  getCurrentTrackId(): string | null {
    return this.currentTrackId;
  }

  setCurrentTrackId(trackId: string): void {
    if (!this.tracks.has(trackId)) {
      console.warn('[MSE] Cannot set current track - not in queue:', trackId);
      return;
    }
    this.currentTrackId = trackId;
  }

  getMediaSourceState(): string {
    return this.mediaSource?.readyState || 'null';
  }

  getSourceBufferState(): { updating: boolean; bufferedRanges: string[] } | null {
    if (!this.sourceBuffer) return null;
    const buffered = this.sourceBuffer.buffered;
    return {
      updating: this.sourceBuffer.updating,
      bufferedRanges: Array.from({length: buffered.length}, (_, i) =>
        `${buffered.start(i).toFixed(1)}-${buffered.end(i).toFixed(1)}`)
    };
  }

  /**
   * Get the track ID that should be playing at the given buffer time
   */
  getTrackIdAtTime(time: number): string | null {
    for (const [trackId, trackInfo] of this.tracks) {
      if (time >= trackInfo.bufferStartTime && time < trackInfo.bufferEndTime) {
        return trackId;
      }
    }
    return null;
  }

  /**
   * Get the current track's buffer info
   */
  getCurrentTrackBufferInfo(): { bufferStartTime: number; bufferEndTime: number } | null {
    if (!this.currentTrackId) return null;
    const trackInfo = this.tracks.get(this.currentTrackId);
    if (!trackInfo) return null;
    return {
      bufferStartTime: trackInfo.bufferStartTime,
      bufferEndTime: trackInfo.bufferEndTime,
    };
  }

  /**
   * Check if the current track is still being transcoded (live playlist)
   */
  isCurrentTrackTranscoding(): boolean {
    if (!this.currentTrackId) return false;
    const trackInfo = this.tracks.get(this.currentTrackId);
    return trackInfo?.levelDetails?.live ?? false;
  }

  private static readonly CODEC_MIME_MAP: Record<string, string> = {
    'flac': 'audio/mp4; codecs="flac"',
    'aac': 'audio/mp4; codecs="mp4a.40.2"',
    'alac': 'audio/mp4; codecs="alac"',
    'mp3': 'audio/mp4; codecs="mp3"',
  };

  /**
   * Get MIME type for codec, returns null if codec is unknown.
   * Used to check browser support before committing to a codec.
   */
  private tryGetCodecMimeType(codec: string): string | null {
    return MSEAudioLoader.CODEC_MIME_MAP[codec.toLowerCase()] ?? null;
  }

  /**
   * Get MIME type for codec, throws if codec is unknown.
   * Use only when codec is known to be supported.
   */
  private getCodecMimeType(codec: string): string {
    const mimeType = this.tryGetCodecMimeType(codec);
    if (!mimeType) {
      throw new Error(`Unsupported codec for MSE: ${codec}`);
    }
    return mimeType;
  }

  destroy(): void {
    this.stopStallRecovery();
    this.appendQueue = [];

    if (this.mediaSource?.readyState === 'open') {
      try {
        this.mediaSource.endOfStream();
      } catch {
        // Ignore
      }
    }

    if (this.audioElement.src) {
      URL.revokeObjectURL(this.audioElement.src);
      this.audioElement.src = '';
    }

    this.sourceBuffer = null;
    this.mediaSource = null;
  }
}
