import { HubConnectionBuilder, HubConnectionState, LogLevel, type HubConnection } from '@microsoft/signalr'
import { getDefaultStore } from 'jotai'
import { api, get, type Track } from '../api/client'
import { uuid } from '../lib/uuid'
import * as engine from '../player/engine'
import { remoteClock } from '../player/mediaSessionMapping'
import { sharedToken } from '../player/shared'
import {
  autoplayAtom, contextAtom, currentAtom, durationAtom, indexAtom, interludeAtom, pausedAtom, positionAtom, queueAtom,
  repeatAtom, savedVolumeAtom, shuffleAtom, volumeAtom, type QueueItem,
} from '../state/atoms'
import {
  devicesAtom, meAtom, playingOnAtom, playerKnownAtom, remoteAtom, remoteClockAtom, setCommandSender, transferFailedAtom,
  transferringAtom, wentOfflineAtom,
} from '../state/remote'
import { contextDto, fromContextDto } from './context'
import { onPageHide, onPageShow } from './pageLifecycle'
import { startInTracks } from './startIndex'
import { dismissWentOffline, failureToast, problemToast, wentOfflineBanner } from './toasts'
import type {
  PlaybackCommand, PlaybackDevice, PlaybackProblem, PlaybackQueue, PlaybackSnapshot, PlaybackState, PlaybackStateReport,
  QueueItemDto, QueueItemReport, RepeatMode, TakeOver, TransferFailed,
} from './types'

/**
 * Play on (docs/plans/remote-control-api.md draft 4) over SignalR at /hubs/playback.
 *
 * This browser profile is one device. Each tab holds a connection; the tabs settle among themselves who acts:
 * - the tab playing audio is the player (engine.isLocalPlayer): it reports state and runs ExecuteCommand and Stop;
 * - the most recently focused tab answers TakeOver;
 * - every other tab, and this browser while another device plays, mirrors the pushed state into the player atoms
 *   and sends its controls as commands (engine routes them while remoteAtom is set).
 * Focus never moves playback: only playing from a tab makes it the player (it tells the others over a BroadcastChannel).
 */

const store = getDefaultStore()
const tabId = uuid()
const focusKey = 'coral.playOnTab'
const channel = !sharedToken && 'BroadcastChannel' in window ? new BroadcastChannel('coral.playback') : null

let conn: HubConnection | null = null
let state: PlaybackState | null = null
let queue: PlaybackQueue | null = null
/** Server clock minus ours, from each state's serverTime. */
let clockOffset = 0
/** A TakeOver that asked to play: don't report until audio has really started, or the old player stops for nothing. */
let pendingTakeOver = false
/**
 * The TakeOver this tab is playing for, echoed in every report until the server shows this device as the player.
 * The server stops a device reporting for a transfer that has ended (a tab that woke up after its transfer timed out).
 * Null for playback started here.
 */
let transferId: string | null = null
const noTransfer = '00000000-0000-0000-0000-000000000000'
let lastActive: string | null = null

const log = (...a: unknown[]) => console.info('[play on]', ...a)

// Vite's dev server: a hot update runs this module again next to the old one, and the old one's timers, listeners
// and channel keep going. Load the whole page again in its place.
if (import.meta.hot) import.meta.hot.accept(() => location.reload())

// MARK: tabs

const markFocus = () => localStorage.setItem(focusKey, tabId)
const answersTakeOver = () => localStorage.getItem(focusKey) === tabId
// A shared album's page loads this module too, and is none of the user's tabs: it takes no part in Play on.
if (!sharedToken) {
  window.addEventListener('focus', markFocus)
  document.addEventListener('visibilitychange', () => { if (document.visibilityState === 'visible' && document.hasFocus()) markFocus() })
  if (document.hasFocus() || !localStorage.getItem(focusKey)) markFocus()
}
window.addEventListener('pagehide', () => {
  if (answersTakeOver()) localStorage.removeItem(focusKey)
  onPageHide({
    connected: conn?.state === HubConnectionState.Connected,
    connectionId: conn?.connectionId,
    sendBeacon: (url, data) => navigator.sendBeacon(url, data),
  })
})
window.addEventListener('pageshow', (e) => onPageShow({ persisted: e.persisted, register: () => void register() }))

type TabMessage = { type: 'claim' | 'who' | 'here'; tab: string }
let playerTabSeen = false
channel?.addEventListener('message', (e: MessageEvent<TabMessage>) => {
  if (e.data.tab === tabId) return
  if (e.data.type === 'who') { if (engine.isLocalPlayer()) channel.postMessage({ type: 'here', tab: tabId }); return }
  if (e.data.type === 'here') { playerTabSeen = true; return }
  if (!engine.isLocalPlayer()) return
  log('another tab plays now')
  engine.release()
  mirror()
})

if (!sharedToken) engine.setClaimListener(() => {
  // Playing started here (a TakeOver sets its id after the engine claims).
  transferId = null
  stopTicker()
  channel?.postMessage({ type: 'claim', tab: tabId })
  setWentOffline(null)
  store.set(remoteClockAtom, null)
  store.set(remoteAtom, false)
  store.set(playingOnAtom, null)
  playShownVolume()
  // The queue may not change (Play here, Play on): report what's there once the engine has set it.
  setTimeout(() => { reportQueue(); reportState() }, 0)
})

/** Playback starts here: the volume the slider shows (the session's) becomes this browser's own. */
function playShownVolume() {
  engine.endVolumeHold()
  engine.setVolume(store.get(volumeAtom))
}

// The slider's 1 s hold ended: show what the player last reported.
engine.setVolumeHoldEndListener(() => {
  if (!engine.isLocalPlayer() && state?.volume != null) store.set(volumeAtom, state.volume)
})

engine.setPlayRejectedListener(() => {
  if (!pendingTakeOver) {
    // A remote's Play or PlayTracks blocked by the autoplay policy: stay idle, and tell the sender
    // (the contract's one problem when nothing in a request can play), so it can ask for a click here.
    const me = store.get(meAtom)
    if (engine.isLocalPlayer() && me) void invoke('ReportProblem', { deviceId: me, trackId: null, reason: 'NeedsUserGesture', message: null })
    return
  }
  pendingTakeOver = false
  log('take over refused: no click on this page yet')
  engine.release()
  void invoke('DeclineTakeOver', 'NeedsUserGesture')
  mirror()
})

// MARK: connection

/** Signed in: connect (and reconnect) to the hub. */
export function startHub() {
  if (conn) return
  conn = new HubConnectionBuilder()
    .withUrl('/hubs/playback')
    .withAutomaticReconnect({ nextRetryDelayInMilliseconds: (r) => Math.min(30_000, 1000 * 2 ** r.previousRetryCount) })
    .configureLogging(LogLevel.Warning)
    .build()
  conn.on('DevicesChanged', (d: PlaybackDevice[]) => setDevices(d))
  conn.on('QueueChanged', (q: PlaybackQueue) => onQueue(q))
  conn.on('StateChanged', (s: PlaybackState) => onState(s))
  conn.on('ExecuteCommand', (c: PlaybackCommand) => { if (engine.isLocalPlayer()) execute(c) })
  conn.on('TakeOver', (t: TakeOver) => { if (answersTakeOver()) takeOver(t) })
  conn.on('Stop', () => {
    if (!engine.isLocalPlayer()) return
    log('stop: another device plays now')
    engine.release()
    mirror()
  })
  conn.on('TransferFailed', (f: TransferFailed) => onTransferFailed(f))
  conn.on('Problem', (p: PlaybackProblem) => onProblem(p))
  conn.onreconnected(() => void register())
  setCommandSender((c, here) => void command(c, here))
  void connect()
}

/** Signed out: drop the connection and the mirrored state. */
export function stopHub() {
  const c = conn
  conn = null
  state = null
  queue = null
  lastActive = null
  stopTicker()
  void c?.stop()
  // This browser's own volume shows again.
  engine.endVolumeHold()
  store.set(volumeAtom, null)
  store.set(remoteClockAtom, null)
  store.set(remoteAtom, false)
  store.set(playingOnAtom, null)
  setWentOffline(null)
  store.set(devicesAtom, [])
  store.set(playerKnownAtom, false)
}

async function connect() {
  const c = conn
  if (!c) return
  try {
    await c.start()
    await register()
  } catch (e) {
    store.set(playerKnownAtom, true)
    log('can’t connect, retrying in 5 s', e)
    setTimeout(() => { if (conn === c && c.state === HubConnectionState.Disconnected) void connect() }, 5000)
  }
}

async function register() {
  if (!conn) return
  try {
    const me = (await get(api.GET('/api/Devices'))).find((d) => d.isCurrent)?.id ?? null
    store.set(meAtom, me)
    const snap = await conn.invoke<PlaybackSnapshot>('Register', true, true)
    log('registered as', me, snap)
    setDevices(snap.devices)
    queue = snap.queue
    state = null
    onState(snap.state)
    if (engine.isLocalPlayer()) { reportQueue(); reportState() }
    else if (snap.state.activeDeviceId === me) await adoptOrphanedPlayback()
  } catch (e) {
    log('register failed', e)
  }
  store.set(playerKnownAtom, true)
}

/**
 * The server says this browser plays, but this tab doesn't (it was reloaded, or the tab that played closed).
 * If no other tab of ours plays either, pick the queue up here, paused, so remotes don't show playback nobody hears.
 */
async function adoptOrphanedPlayback() {
  playerTabSeen = false
  channel?.postMessage({ type: 'who', tab: tabId })
  await new Promise((r) => setTimeout(r, 500))
  if (playerTabSeen || engine.isLocalPlayer() || !state || !queue || state.activeDeviceId !== store.get(meAtom)) return
  log('this browser was the player, but no tab plays: picking it up here, paused')
  takeOver({ state, queue, play: false })
}

async function invoke(method: string, ...args: unknown[]) {
  if (conn?.state !== HubConnectionState.Connected) return
  try {
    await conn.invoke(method, ...args)
  } catch (e) {
    log(method, 'refused', e)
  }
}

/**
 * A command for the player. The server refuses it with NoActivePlayer when the player has gone (its browser closed)
 * before the server gave up on it: a command that starts playback (`here`) then plays in this tab.
 */
async function command(c: PlaybackCommand, here?: () => void) {
  if (conn?.state !== HubConnectionState.Connected) return
  try {
    await conn.invoke('Command', c)
  } catch (e) {
    log('Command refused', c.kind, e)
    const noPlayer = e instanceof Error && e.message.includes('NoActivePlayer')
    if (!noPlayer || !here || engine.isLocalPlayer() || store.get(transferringAtom)) return
    log('no player online: playing here')
    store.set(remoteAtom, false)
    here()
    // It had nothing to play: keep mirroring.
    if (!engine.isLocalPlayer()) mirror()
  }
}

/** Play on <device>: the current player keeps playing until the new one has started. */
export function transfer(deviceId: string) {
  const playing = !store.get(pausedAtom)
  if (deviceId === store.get(meAtom)) {
    // This browser: take over here (another tab or device is playing), or nothing to do.
    if (!store.get(remoteAtom)) return
  }
  store.set(transferringAtom, deviceId)
  // The ring shows for up to 10 s; TransferFailed (Timeout) follows if the device never reports.
  window.setTimeout(() => { if (store.get(transferringAtom) === deviceId) store.set(transferringAtom, null) }, 10_000)
  void conn?.invoke('Transfer', deviceId, playing).catch((e: unknown) => {
    store.set(transferringAtom, null)
    const device = store.get(devicesAtom).find((d) => d.id === deviceId)
    const code = e instanceof Error ? e.message : ''
    failureToast(device, code.includes('DeviceOffline') ? 'DeviceOffline' : 'Timeout', stayedOn(deviceId))
  })
}

/** "Play here" on the went-offline strip: resume the last queue where it stopped. */
export function playHere() {
  engine.toggle()
}

// MARK: incoming

function setDevices(d: PlaybackDevice[]) {
  store.set(devicesAtom, d)
  // The device that went offline is back: its banner goes.
  const off = store.get(wentOfflineAtom)
  if (off && d.some((x) => x.id === off.id && x.isOnline)) { setWentOffline(null); mirror() }
  updatePlayingOn()
}

function onQueue(q: PlaybackQueue) {
  if (queue && q.queueRevision < queue.queueRevision) return
  queue = q
  mirror()
}

function onState(s: PlaybackState) {
  if (state && s.revision < state.revision) return
  clockOffset = Date.parse(s.serverTime) - Date.now()
  const before = lastActive
  state = s
  lastActive = s.activeDeviceId
  if (transferId && s.activeDeviceId === store.get(meAtom)) transferId = null
  const pending = store.get(transferringAtom)
  if (pending && s.activeDeviceId === pending) store.set(transferringAtom, null)
  // The player went away (the server waited 20 s for it): the strip offers to play here.
  const me = store.get(meAtom)
  if (s.activeDeviceId) setWentOffline(null)
  else if (before && before !== me && !engine.isLocalPlayer()) {
    setWentOffline(store.get(devicesAtom).find((d) => d.id === before) ?? { id: before, name: 'The other device', kind: 'Desktop', isOnline: false, isActive: false, canPlay: true, supportsVolume: false, lastActiveAt: null })
  }
  mirror()
}

function setWentOffline(d: PlaybackDevice | null) {
  store.set(wentOfflineAtom, d)
  if (d) wentOfflineBanner(d, playHere)
  else dismissWentOffline()
}

function onTransferFailed(f: TransferFailed) {
  // Our own TakeOver failed before the server made us the player (e.g. it timed out while this tab was asleep):
  // drop it, playing or paused, and mirror whoever still plays.
  if (transferId && f.transferId === transferId && f.deviceId === store.get(meAtom)) {
    transferId = null
    if (engine.isLocalPlayer() && state?.activeDeviceId !== store.get(meAtom)) {
      log('take over dropped: its transfer failed', f.reason)
      pendingTakeOver = false
      window.clearTimeout(reportTimer)
      engine.release()
      mirror()
    }
  }
  if (store.get(transferringAtom) === f.deviceId) store.set(transferringAtom, null)
  store.set(transferFailedAtom, (n) => n + 1)
  failureToast(store.get(devicesAtom).find((d) => d.id === f.deviceId), f.reason, stayedOn(f.deviceId))
}

/** After a failed transfer: the third device still playing, null when the music stayed on this browser, or 'nothing' when nothing is loaded anywhere. */
function stayedOn(target: string) {
  const active = state?.activeDeviceId
  if (active === store.get(meAtom)) return null
  // No player anywhere: the music "stayed" here only if this tab has its own queue loaded (paused), not a mirror.
  if (!active || active === target) return engine.isLocalPlayer() && store.get(queueAtom).length ? null : 'nothing'
  return store.get(devicesAtom).find((d) => d.id === active) ?? null
}

function onProblem(p: PlaybackProblem) {
  if (p.deviceId === store.get(meAtom)) return
  const title = store.get(queueAtom).find((i) => i.track.id === p.trackId)?.track.title
  problemToast(store.get(devicesAtom).find((d) => d.id === p.deviceId), p, title)
}

function updatePlayingOn() {
  const s = state
  const remote = store.get(remoteAtom)
  const me = store.get(meAtom)
  const device = remote && s?.activeDeviceId && s.activeDeviceId !== me ? store.get(devicesAtom).find((d) => d.id === s.activeDeviceId) ?? null : null
  store.set(playingOnAtom, device)
}

// MARK: mirroring another player

const toItem = (i: QueueItemDto): QueueItem | null => (i.track ? { key: i.itemId, track: i.track, auto: i.auto, playlistId: i.playlistId, seedTrackId: i.seedTrackId ?? null } : null)
const repeatFrom = (r: RepeatMode) => (r === 'All' ? 'all' : r === 'One' ? 'one' : 'off')
let mirroredQueue = -1
let mirroredTrack: string | null = null
/** The one interval that moves the mirrored position. Every way out of mirroring stops it. */
let ticker = 0
function stopTicker() {
  window.clearInterval(ticker)
  ticker = 0
}

/** Shows the pushed state in the player atoms while this tab isn't the player. */
function mirror() {
  const s = state
  const offline = store.get(wentOfflineAtom)
  const remote = !engine.isLocalPlayer() && !!s?.activeDeviceId
  store.set(remoteAtom, remote)
  updatePlayingOn()
  stopTicker()
  if (engine.isLocalPlayer() || !s || !queue || (!remote && !offline)) {
    mirroredQueue = -1
    store.set(remoteClockAtom, null)
    return
  }
  if (mirroredQueue !== queue.queueRevision) {
    store.set(queueAtom, queue.items.map(toItem).filter((i): i is QueueItem => !!i))
    mirroredQueue = queue.queueRevision
  }
  const items = store.get(queueAtom)
  store.set(indexAtom, items.findIndex((i) => i.key === s.currentItemId))
  const interlude = s.interlude ? toItem(s.interlude) : null
  if (store.get(interludeAtom)?.key !== interlude?.key) store.set(interludeAtom, interlude)
  store.set(pausedAtom, !s.isPlaying || !remote)
  store.set(shuffleAtom, s.shuffle)
  store.set(repeatAtom, repeatFrom(s.repeat))
  store.set(autoplayAtom, s.autoplay)
  // A slider moved here holds its value until 1 s after the last change.
  if (s.volume != null && !engine.volumeHeld()) store.set(volumeAtom, s.volume)
  store.set(contextAtom, fromContextDto(s.context))
  const current = store.get(currentAtom)
  store.set(durationAtom, current?.track.durationInSeconds ?? 0)
  if (current && current.track.id !== mirroredTrack) {
    mirroredTrack = current.track.id
    void engine.loadMoreLikeThis(current.track)
  }
  const position = () => {
    const ms = s.positionMs + (s.isPlaying && remote ? Date.now() + clockOffset - Date.parse(s.updatedAt) : 0)
    store.set(positionAtom, Math.max(0, Math.min(ms / 1000, store.get(durationAtom) || Infinity)))
  }
  position()
  // The OS media controls, once per pushed state: set last, so they see this state's track and length.
  store.set(remoteClockAtom, remoteClock(s, { remote, clockOffset }))
  if (s.isPlaying && remote) ticker = window.setInterval(position, 250)
}

// MARK: being the player

function takeOver(t: TakeOver) {
  if (t.play && navigator.userActivation && !navigator.userActivation.hasBeenActive) {
    log('take over refused: no click on this page yet')
    void invoke('DeclineTakeOver', 'NeedsUserGesture')
    return
  }
  log('taking over', t)
  queue = t.queue
  state = t.state
  const s = t.state
  const items = t.queue.items.map(toItem).filter((i): i is QueueItem => !!i)
  store.set(shuffleAtom, s.shuffle)
  store.set(repeatAtom, repeatFrom(s.repeat))
  store.set(autoplayAtom, s.autoplay)
  // The session's volume becomes this browser's own.
  engine.endVolumeHold()
  if (s.volume != null) store.set(savedVolumeAtom, s.volume)
  store.set(volumeAtom, null)
  store.set(contextAtom, fromContextDto(s.context))
  pendingTakeOver = t.play
  const elapsed = s.isPlaying ? Date.now() + clockOffset - Date.parse(s.updatedAt) : 0
  engine.takeOver(items, items.findIndex((i) => i.key === s.currentItemId), s.interlude ? toItem(s.interlude) : null,
    (s.positionMs + Math.max(0, elapsed)) / 1000, t.play, s.unshuffledOrder)
  // After engine.takeOver: its claim clears the id for playback started here.
  transferId = t.transferId && t.transferId !== noTransfer ? t.transferId : null
  // Picked up paused, or with nothing queued: active and idle, reported now; no audio will start.
  if (!t.play) reportSoon()
}

const toReport = (i: QueueItem): QueueItemReport => ({ itemId: i.key, trackId: i.track.id, auto: !!i.auto, playlistId: i.added ? null : i.playlistId ?? null, seedTrackId: i.seedTrackId ?? null })

function reportQueue() {
  if (!engine.isLocalPlayer()) return
  void invoke('ReportQueue', store.get(queueAtom).map(toReport))
}

let lastReport = { at: 0, position: 0, playing: false }
function reportState() {
  if (!engine.isLocalPlayer() || pendingTakeOver) return
  const interlude = store.get(interludeAtom)
  const r = store.get(repeatAtom)
  const report: PlaybackStateReport = {
    currentItemId: store.get(queueAtom)[store.get(indexAtom)]?.key ?? null,
    interlude: interlude ? toReport(interlude) : null,
    isPlaying: !store.get(pausedAtom),
    positionMs: Math.round(store.get(positionAtom) * 1000),
    shuffle: store.get(shuffleAtom),
    unshuffledOrder: engine.unshuffledOrder(),
    repeat: r === 'all' ? 'All' : r === 'one' ? 'One' : 'Off',
    autoplay: store.get(autoplayAtom),
    volume: store.get(volumeAtom),
    context: contextDto(store.get(contextAtom)),
    transferId,
  }
  lastReport = { at: Date.now(), position: store.get(positionAtom), playing: report.isPlaying }
  void invoke('ReportState', report)
}

let reportTimer = 0
const reportSoon = () => {
  window.clearTimeout(reportTimer)
  reportTimer = window.setTimeout(reportState, 60)
}

store.sub(queueAtom, () => { if (engine.isLocalPlayer()) { reportQueue(); reportSoon() } })
for (const a of [indexAtom, interludeAtom, shuffleAtom, repeatAtom, autoplayAtom, volumeAtom, contextAtom]) {
  store.sub(a, () => { if (engine.isLocalPlayer()) reportSoon() })
}
store.sub(pausedAtom, () => { if (engine.isLocalPlayer()) reportSoon() })
// A TakeOver that asked to play reports once the audio has started. Not from pausedAtom: a tab that
// mirrored another device's playback already shows playing, so the atom doesn't change.
engine.setStartedListener(() => {
  if (!pendingTakeOver || !engine.isLocalPlayer()) return
  pendingTakeOver = false
  reportState()
})
// Seeks: the position jumped away from where the last report says it should be.
store.sub(positionAtom, () => {
  if (!engine.isLocalPlayer()) return
  const expected = lastReport.position + (lastReport.playing ? (Date.now() - lastReport.at) / 1000 : 0)
  if (Math.abs(store.get(positionAtom) - expected) > 1.5) reportSoon()
})
// Every ~10 s while playing, so remotes' clocks don't drift.
window.setInterval(() => { if (engine.isLocalPlayer() && !store.get(pausedAtom)) reportState() }, 10_000)

/** A command from a remote, run here as if clicked. */
function execute(c: PlaybackCommand) {
  log('command', c)
  const items = store.get(queueAtom)
  const tracks: Track[] = c.tracks ?? []
  switch (c.kind) {
    case 'Play': if (store.get(pausedAtom)) engine.toggle(); break
    case 'Pause': if (!store.get(pausedAtom)) engine.toggle(); break
    case 'Next': engine.next(); break
    case 'Previous': engine.previous(); break
    case 'Seek': engine.seek((c.positionMs ?? 0) / 1000); break
    case 'JumpTo': { const i = items.findIndex((x) => x.key === c.itemId); if (i >= 0) engine.playIndex(i); break }
    case 'PlayTracks': {
      store.set(contextAtom, fromContextDto(c.context))
      if (tracks.length) engine.playTracks(tracks, startInTracks(c), fromContextDto(c.context))
      else log('PlayTracks without track details: can’t play', c.trackIds)
      break
    }
    case 'PlayNext': case 'AddToQueue': if (tracks.length) engine.addToQueue(tracks, c.kind === 'PlayNext'); break
    case 'PlayInterlude': if (tracks[0]) engine.playInterlude(tracks[0]); break
    case 'Remove': {
      // Removing the playing entry is refused (contract); unknown ids are ignored.
      const playing = items[store.get(indexAtom)]?.key
      engine.removeManyFromQueue((c.itemIds ?? []).filter((k) => k !== playing && items.some((x) => x.key === k)))
      break
    }
    case 'Move': {
      const from = items.findIndex((x) => x.key === c.itemId)
      if (from < 0) break
      const rest = items.filter((x) => x.key !== c.itemId)
      const to = c.afterItemId ? rest.findIndex((x) => x.key === c.afterItemId) + 1 : 0
      engine.moveInQueue(from, to)
      break
    }
    case 'SetShuffle': engine.setShuffle(!!c.on); break
    case 'SetRepeat': store.set(repeatAtom, repeatFrom(c.repeat ?? 'Off')); break
    case 'SetAutoplay': engine.setAutoplay(!!c.on); break
    case 'SetVolume': engine.setVolume(c.volume ?? store.get(volumeAtom)); break
  }
}
