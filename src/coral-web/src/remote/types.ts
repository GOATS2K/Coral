import type { Track } from '../api/client'

/**
 * The /hubs/playback messages (plans/remote-control-api.md, draft 4), as JSON. Written by hand until the hub's DTOs
 * reach openapi.json (PlaybackHubTypesDto); then these become aliases of the generated schemas.
 */
export type DeviceKind = 'Phone' | 'Tablet' | 'Desktop' | 'Web'
export type RepeatMode = 'Off' | 'All' | 'One'
export type ContextKind = 'None' | 'Album' | 'Playlist' | 'Artist' | 'Search' | 'Tracks' | 'Favorites' | 'Discography' | 'Other'
export type ProblemReason = 'NotDownloaded' | 'UnsupportedFormat' | 'NotFound' | 'NeedsUserGesture' | 'Other'
export type TransferFailure = 'Timeout' | 'Declined' | 'NeedsUserGesture' | 'DeviceOffline'

export interface PlaybackDevice {
  id: string
  name: string
  kind: DeviceKind
  isOnline: boolean
  isActive: boolean
  canPlay: boolean
  supportsVolume: boolean
  lastActiveAt: string | null
}

export interface PlaybackContextDto { kind: ContextKind; id?: string | null; name?: string | null }

export interface QueueItemReport { itemId: string; trackId: string; auto: boolean; playlistId: string | null }
export interface QueueItemDto extends QueueItemReport { track: Track | null }
export interface PlaybackQueue { queueRevision: number; items: QueueItemDto[] }

export interface PlaybackStateReport {
  currentItemId: string | null
  interlude: QueueItemReport | null
  isPlaying: boolean
  positionMs: number
  shuffle: boolean
  unshuffledOrder: string[] | null
  repeat: RepeatMode
  autoplay: boolean
  volume: number | null
  context: PlaybackContextDto | null
}

export interface PlaybackState extends Omit<PlaybackStateReport, 'interlude'> {
  revision: number
  activeDeviceId: string | null
  queueRevision: number
  interlude: QueueItemDto | null
  updatedAt: string
  serverTime: string
}

export interface PlaybackSnapshot { devices: PlaybackDevice[]; state: PlaybackState; queue: PlaybackQueue }

export type CommandKind =
  | 'Play' | 'Pause' | 'Next' | 'Previous' | 'Seek' | 'JumpTo' | 'PlayTracks' | 'PlayNext' | 'AddToQueue' | 'Remove'
  | 'Move' | 'PlayInterlude' | 'SetShuffle' | 'SetRepeat' | 'SetAutoplay' | 'SetVolume'

export interface PlaybackCommand {
  kind: CommandKind
  positionMs?: number
  itemId?: string
  afterItemId?: string | null
  itemIds?: string[]
  trackIds?: string[]
  startIndex?: number
  context?: PlaybackContextDto | null
  on?: boolean
  repeat?: RepeatMode
  volume?: number
}

export interface TakeOver { state: PlaybackState; queue: PlaybackQueue; play: boolean }
export interface TransferFailed { deviceId: string; reason: TransferFailure }
export interface PlaybackProblem { deviceId: string; trackId: string | null; reason: ProblemReason; message: string | null }
