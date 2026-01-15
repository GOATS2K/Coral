import { useAtom, useAtomValue, useSetAtom } from 'jotai';
import type { SimpleTrackDto } from '@/lib/client/schemas';
import { playerStateAtom, playbackStateAtom, PlaybackInitializer, volumeAtom, eqSettingsAtom, EQAction } from '@/lib/state';
import { usePlayerContext } from './player-context';
import type { WebPlayerContext } from './player-provider.web';
import { EQ_PRESETS, EQFrequency } from './equalizer-types';

export function usePlayer() {
  const { player } = usePlayerContext() as WebPlayerContext;
  const [state, setState] = useAtom(playerStateAtom);
  const playbackState = useAtomValue(playbackStateAtom);
  const setPlaybackState = useSetAtom(playbackStateAtom);
  const [volumeState, setVolumeState] = useAtom(volumeAtom);
  const [eqSettings, setEQSettings] = useAtom(eqSettingsAtom);

  // Derive current track
  const currentTrack = state.queue[state.currentIndex] || null;

  const play = async (tracks: SimpleTrackDto[], startIndex: number = 0, initializer?: PlaybackInitializer) => {
    if (!player) {
      console.warn('[usePlayer] player is null, cannot play');
      return;
    }

    setState({ type: 'setQueue', queue: tracks, index: startIndex, initializer });
    await player.loadQueue(tracks, startIndex);
  };

  const togglePlayPause = async () => {
    if (!player) return;
    await player.togglePlayPause();
  };

  const skip = async (direction: 1 | -1) => {
    if (!player) return;

    // Player handles repeat mode logic internally
    await player.skip(direction);

    // State will be updated via trackChangeCallback
  };

  const seekTo = async (newPosition: number) => {
    if (!player) return;

    // Optimistically update position to avoid visual bounce
    setPlaybackState((prev) => ({
      ...prev,
      position: newPosition
    }));

    player.seekTo(newPosition);
  };

  const playFromIndex = async (index: number) => {
    if (!player || index < 0 || index >= state.queue.length) return;

    setState({ type: 'setCurrentIndex', index });
    await player.playFromIndex(index);
  };

  const setVolume = (newVolume: number) => {
    if (!player) return;
    player.setVolume(newVolume);
    setVolumeState({ ...volumeState, volume: newVolume, isMuted: false });
  };

  const toggleMute = () => {
    if (!player) return;
    if (volumeState.isMuted) {
      // Unmute: restore previous volume
      player.setVolume(volumeState.preMuteVolume);
      setVolumeState({ ...volumeState, isMuted: false });
    } else {
      // Mute: save current volume, set to 0
      player.setVolume(0);
      setVolumeState({ ...volumeState, isMuted: true, preMuteVolume: volumeState.volume });
    }
  };

  // EQ controls
  const setEQBandGain = (frequency: EQFrequency, gain: number) => {
    if (!player?.setEQBandGain) return;
    player.setEQBandGain(frequency, gain);
    setEQSettings({ type: 'setBandGain', frequency, gain });
  };

  const setEQEnabled = (enabled: boolean) => {
    if (!player?.setEQEnabled) return;
    player.setEQEnabled(enabled);
    setEQSettings({ type: 'setEnabled', enabled });
  };

  const applyEQPreset = (presetName: string) => {
    if (!player?.applyEQSettings) return;
    const preset = EQ_PRESETS.find((p) => p.name === presetName);
    if (!preset) return;

    player.applyEQSettings({ enabled: eqSettings.enabled, bands: preset.gains, activePreset: presetName });
    setEQSettings({ type: 'applyPreset', presetName, bands: preset.gains });
  };

  const resetEQ = () => {
    if (!player?.resetEQ) return;
    player.resetEQ();
    setEQSettings({ type: 'reset' });
  };

  return {
    // From playerStateAtom
    activeTrack: currentTrack,
    queue: state.queue,
    currentIndex: state.currentIndex,
    repeat: state.repeat,
    isShuffled: state.isShuffled,

    // From playbackStateAtom
    isPlaying: playbackState.isPlaying,
    progress: {
      position: playbackState.position,
      duration: playbackState.duration
    },

    // Volume state (reactive)
    volume: volumeState.volume,
    isMuted: volumeState.isMuted,

    // EQ state
    eqSettings,

    // Actions
    play,
    togglePlayPause,
    skip,
    seekTo,
    setVolume,
    toggleMute,
    playFromIndex,

    // EQ actions
    setEQBandGain,
    setEQEnabled,
    applyEQPreset,
    resetEQ,
  };
}

// Actions-only hook - no state subscriptions, prevents unnecessary re-renders
export function usePlayerActions() {
  const { player } = usePlayerContext() as WebPlayerContext;
  const setState = useSetAtom(playerStateAtom);
  const setPlaybackState = useSetAtom(playbackStateAtom);
  const setVolumeState = useSetAtom(volumeAtom);

  const play = async (tracks: SimpleTrackDto[], startIndex: number = 0, initializer?: PlaybackInitializer) => {
    if (!player) {
      console.warn('[usePlayerActions] player is null, cannot play');
      return;
    }

    setState({ type: 'setQueue', queue: tracks, index: startIndex, initializer });
    await player.loadQueue(tracks, startIndex);
    if (!player.getIsPlaying()) {
      player.togglePlayPause();
    }
  };

  const togglePlayPause = async () => {
    if (!player) return;
    await player.togglePlayPause();
  };

  const skip = async (direction: 1 | -1) => {
    if (!player) return;
    await player.skip(direction);
  };

  const seekTo = async (newPosition: number) => {
    if (!player) return;

    // Optimistically update position to avoid visual bounce
    setPlaybackState((prev) => ({
      ...prev,
      position: newPosition
    }));

    player.seekTo(newPosition);
  };

  const playFromIndex = async (index: number) => {
    if (!player) return;
    // Can't check queue length without subscribing to state
    setState({ type: 'setCurrentIndex', index });
    await player.playFromIndex(index);
  };

  const setVolume = (newVolume: number) => {
    if (!player) return;
    player.setVolume(newVolume);
    setVolumeState((prev) => ({ ...prev, volume: newVolume, isMuted: false }));
  };

  const toggleMute = () => {
    if (!player) return;
    setVolumeState((prev) => {
      if (prev.isMuted) {
        player.setVolume(prev.preMuteVolume);
        return { ...prev, isMuted: false };
      } else {
        player.setVolume(0);
        return { ...prev, isMuted: true, preMuteVolume: prev.volume };
      }
    });
  };

  return {
    play,
    togglePlayPause,
    skip,
    seekTo,
    setVolume,
    toggleMute,
    playFromIndex,
  };
}
