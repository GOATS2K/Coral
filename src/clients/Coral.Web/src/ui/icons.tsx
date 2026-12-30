import type { ReactNode } from 'react'

/** Icon set, 24-unit grid. */

function Stroke({ size = 18, width = 1.75, children }: { size?: number; width?: number; children: ReactNode }) {
  return (
    <svg width={size} height={size} viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth={width}
      strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">{children}</svg>
  )
}

function Fill({ size = 18, children }: { size?: number; children: ReactNode }) {
  return <svg width={size} height={size} viewBox="0 0 24 24" fill="currentColor" aria-hidden="true">{children}</svg>
}

type P = { size?: number }

export const Back = (p: P) => <Stroke {...p}><path d="M15 6l-6 6 6 6" /></Stroke>
export const Forward = (p: P) => <Stroke {...p}><path d="M9 6l6 6-6 6" /></Stroke>
export const Down = (p: P) => <Stroke {...p}><path d="M6 9l6 6 6-6" /></Stroke>
export const Chevron = (p: P) => <Stroke {...p}><path d="M9 6l6 6-6 6" /></Stroke>
export const Pause = (p: P) => <Fill {...p}><rect x="6" y="4.5" width="4" height="15" rx="1.3" /><rect x="14" y="4.5" width="4" height="15" rx="1.3" /></Fill>
export const Play = (p: P) => <Fill {...p}><path d="M8 5.6a1 1 0 0 1 1.5-.9l10 6.4a1 1 0 0 1 0 1.8l-10 6.4A1 1 0 0 1 8 18.4z" /></Fill>
export const Shuffle = (p: P) => (
  <Stroke {...p}><path d="M3 7h3c5 0 6 10 11 10h4M3 17h3c2 0 3.2-1.6 4.2-3.4M13.8 9.4C14.8 7.6 16 7 18 7h3" /><path d="M18 4l3 3-3 3M18 14l3 3-3 3" /></Stroke>
)
export const Heart = ({ filled, ...p }: P & { filled?: boolean }) =>
  filled
    ? <Fill {...p}><path d="M12 20s-7-4.4-7-10a4 4 0 0 1 7-2.6A4 4 0 0 1 19 10c0 5.6-7 10-7 10z" /></Fill>
    : <Stroke {...p}><path d="M12 20s-7-4.4-7-10a4 4 0 0 1 7-2.6A4 4 0 0 1 19 10c0 5.6-7 10-7 10z" /></Stroke>
export const More = (p: P) => <Fill {...p}><circle cx="5" cy="12" r="1.6" /><circle cx="12" cy="12" r="1.6" /><circle cx="19" cy="12" r="1.6" /></Fill>
export const Search = (p: P) => <Stroke {...p}><circle cx="11" cy="11" r="6.5" /><path d="M20 20l-4.2-4.2" /></Stroke>
export const Home = ({ active, ...p }: P & { active?: boolean }) => (
  <Stroke {...p} width={active ? 1.9 : 1.75}><path d="M4 10.5L12 4l8 6.5V19a1 1 0 0 1-1 1h-4.5v-5.5h-5V20H5a1 1 0 0 1-1-1z" /></Stroke>
)
export const Person = ({ active, ...p }: P & { active?: boolean }) => (
  <Stroke {...p} width={active ? 1.9 : 1.75}><circle cx="12" cy="8.5" r="3.8" /><path d="M4.5 20c.8-3.6 3.8-5.5 7.5-5.5s6.7 1.9 7.5 5.5" /></Stroke>
)
export const Albums = ({ active, ...p }: P & { active?: boolean }) => (
  <Stroke {...p} width={active ? 1.9 : 1.75}><rect x="4" y="7" width="13" height="13" rx="2" /><path d="M7 4h11a2 2 0 0 1 2 2v11" /><circle cx="10.5" cy="13.5" r="2.2" /></Stroke>
)
/** The Tracks nav row: the note, with the nav icons' active stroke. */
export const Tracks = ({ active, ...p }: P & { active?: boolean }) => (
  <Stroke {...p} width={active ? 1.9 : 1.75}><path d="M9 18V6l10-2v12" /><circle cx="6.5" cy="18" r="2.5" /><circle cx="16.5" cy="16" r="2.5" /></Stroke>
)
export const Playlists = ({ active, ...p }: P & { active?: boolean }) => (
  <Stroke {...p} width={active ? 1.9 : 1.75}><path d="M4 6h11M4 11h11M4 16h6" /><path d="M18 18.5V9l3-1" /><circle cx="16" cy="18.5" r="2" /></Stroke>
)
export const Clock = (p: P) => <Stroke {...p}><circle cx="12" cy="12" r="8" /><path d="M12 7.5V12l3 2" /></Stroke>
export const ArrowUp = (p: P) => <Stroke {...p} width={3}><path d="M12 19V5M6 11l6-6 6 6" /></Stroke>
export const ArrowDown = (p: P) => <Stroke {...p}><path d="M12 4v11M7 10.5l5 5 5-5M5 20h14" /></Stroke>
export const Link = (p: P) => <Stroke {...p}><path d="M10 14a4 4 0 0 0 5.7 0l3-3A4 4 0 0 0 13 5.3l-1 1M14 10a4 4 0 0 0-5.7 0l-3 3A4 4 0 0 0 11 18.7l1-1" /></Stroke>
export const Gear = (p: P) => (
  <Stroke {...p}><circle cx="12" cy="12" r="3" /><path d="M19.4 15a1.7 1.7 0 0 0 .3 1.8l.1.1a2 2 0 1 1-2.8 2.8l-.1-.1a1.7 1.7 0 0 0-1.8-.3 1.7 1.7 0 0 0-1 1.5V21a2 2 0 1 1-4 0v-.1a1.7 1.7 0 0 0-1.1-1.5 1.7 1.7 0 0 0-1.8.3l-.1.1a2 2 0 1 1-2.8-2.8l.1-.1a1.7 1.7 0 0 0 .3-1.8 1.7 1.7 0 0 0-1.5-1H3a2 2 0 1 1 0-4h.1a1.7 1.7 0 0 0 1.5-1.1 1.7 1.7 0 0 0-.3-1.8l-.1-.1a2 2 0 1 1 2.8-2.8l.1.1a1.7 1.7 0 0 0 1.8.3H9a1.7 1.7 0 0 0 1-1.5V3a2 2 0 1 1 4 0v.1a1.7 1.7 0 0 0 1 1.5 1.7 1.7 0 0 0 1.8-.3l.1-.1a2 2 0 1 1 2.8 2.8l-.1.1a1.7 1.7 0 0 0-.3 1.8V9a1.7 1.7 0 0 0 1.5 1H21a2 2 0 1 1 0 4h-.1a1.7 1.7 0 0 0-1.5 1z" /></Stroke>
)
export const Previous = (p: P) => <Fill {...p}><path d="M5.5 5.5a1 1 0 0 1 2 0v13a1 1 0 0 1-2 0zM19.3 5.6a1 1 0 0 1 1.5.9v11a1 1 0 0 1-1.5.9l-9.2-5.5a1 1 0 0 1 0-1.8z" /></Fill>
export const Next = (p: P) => <Fill {...p}><path d="M18.5 5.5a1 1 0 0 0-2 0v13a1 1 0 0 0 2 0zM4.7 5.6a1 1 0 0 0-1.5.9v11a1 1 0 0 0 1.5.9l9.2-5.5a1 1 0 0 0 0-1.8z" /></Fill>
export const Repeat = ({ one, ...p }: P & { one?: boolean }) => (
  <Stroke {...p}>
    <path d="M4 11V9a3 3 0 0 1 3-3h13M17 3l3 3-3 3M20 13v2a3 3 0 0 1-3 3H4M7 21l-3-3 3-3" />
    {one && <path d="M11.5 10.5l1-.5v4" strokeWidth={1.6} />}
  </Stroke>
)
export const UpNext = (p: P) => <Stroke {...p}><path d="M4 6h12M4 11h12M4 16h7" /><path d="M15 14.5v5l4-2.5z" /></Stroke>
export const Volume = ({ muted, ...p }: P & { muted?: boolean }) => (
  <Stroke {...p}><path d="M4 9.5h3l4.5-4v13l-4.5-4H4z" />{muted ? <path d="M16 9.5l5 5M21 9.5l-5 5" /> : <path d="M15.5 9a4 4 0 0 1 0 6M18 6.5a7.5 7.5 0 0 1 0 11" />}</Stroke>
)
export const Close = (p: P) => <Stroke {...p}><path d="M6 6l12 12M18 6L6 18" /></Stroke>
export const Autoplay = (p: P) => (
  <Stroke {...p} width={2}><path d="M7.5 15.5c-2 0-3.5-1.6-3.5-3.5s1.5-3.5 3.5-3.5c3.5 0 5.5 7 9 7 2 0 3.5-1.6 3.5-3.5s-1.5-3.5-3.5-3.5c-3.5 0-5.5 7-9 7z" /></Stroke>
)
export const Grid = (p: P) => <Stroke {...p}><rect x="4" y="4" width="7" height="7" rx="1.5" /><rect x="13" y="4" width="7" height="7" rx="1.5" /><rect x="4" y="13" width="7" height="7" rx="1.5" /><rect x="13" y="13" width="7" height="7" rx="1.5" /></Stroke>
export const List = (p: P) => <Stroke {...p}><path d="M4 6h12M4 11h12M4 16h7" /><path d="M15 14.5v5l4-2.5z" /></Stroke>
export const Merge = (p: P) => <Stroke {...p}><path d="M7 4v6a4 4 0 0 0 4 4h6" /><path d="M7 20v-6" /><path d="M14 11l3 3-3 3" /></Stroke>
export const Check = (p: P) => <Stroke {...p}><path d="M5 12.5l4.5 4.5L19 7" /></Stroke>
export const PlayNext = (p: P) => <Stroke {...p}><path d="M4 6h10M4 11h10" /><path d="M4 16h6" /><path d="M15 13.5v6l5-3z" /></Stroke>
export const AddToQueue = (p: P) => <Stroke {...p}><path d="M4 6h12M4 11h12M4 16h7" /><path d="M17 14v6M14 17h6" /></Stroke>
export const Trash = (p: P) => <Stroke {...p}><path d="M4.5 7h15M9.5 7V5a1 1 0 0 1 1-1h3a1 1 0 0 1 1 1v2M6.5 7l1 12a1.5 1.5 0 0 0 1.5 1.4h6a1.5 1.5 0 0 0 1.5-1.4l1-12" /></Stroke>
export const Pencil = (p: P) => <Stroke {...p}><path d="M5 19l1-4L16 5l3 3L9 18z" /><path d="M14 7l3 3" /></Stroke>
export const Devices = (p: P) => <Stroke {...p}><rect x="3" y="5" width="13" height="10" rx="1.5" /><path d="M1.5 18h16" /><rect x="17.5" y="9" width="5" height="10" rx="1.2" /></Stroke>
export const Folder = (p: P) => <Stroke {...p}><path d="M3.5 7a2 2 0 0 1 2-2h4l2 2.5h7a2 2 0 0 1 2 2V17a2 2 0 0 1-2 2h-13a2 2 0 0 1-2-2z" /></Stroke>
export const Waveform = (p: P) => <Stroke {...p}><path d="M3 12h2M7 8v8M11 5v14M15 9v6M19 7v10M21 12h0" /></Stroke>
export const Contrast = (p: P) => <Stroke {...p}><circle cx="12" cy="12" r="8" /><path d="M12 4a8 8 0 0 0 0 16z" fill="currentColor" /></Stroke>
export const Music = (p: P) => <Stroke {...p}><path d="M9 18V6l10-2v12" /><circle cx="6.5" cy="18" r="2.5" /><circle cx="16.5" cy="16" r="2.5" /></Stroke>
export const ChevronDown = (p: P) => <Stroke {...p} width={2}><path d="M7 10l5 5 5-5" /></Stroke>
export const Warning = (p: P) => <Stroke {...p}><path d="M12 4l9 16H3z" /><path d="M12 10v4.5M12 17.5h.01" /></Stroke>
export const Minus = (p: P) => <Stroke {...p}><path d="M5 12h14" /></Stroke>
export const Sort = (p: P) => <Stroke {...p}><path d="M7 4v16M3.5 16.5L7 20l3.5-3.5M17 20V4M13.5 7.5L17 4l3.5 3.5" /></Stroke>
export const Refresh = (p: P) => <Stroke {...p}><path d="M20 12a8 8 0 1 1-2.34-5.66M20 4v5h-5" /></Stroke>
export const Plus = (p: P) => <Stroke {...p}><path d="M12 5v14M5 12h14" /></Stroke>
export const Note = (p: P) => <Stroke {...p}><path d="M9 18V6l10-2v12" /><circle cx="6.5" cy="18" r="2.5" /><circle cx="16.5" cy="16" r="2.5" /></Stroke>
/** Key notation: piano keys. */
export const PianoKeys = (p: P) => <Stroke {...p}><rect x="3.5" y="5" width="17" height="14" rx="2" /><path d="M8 19v-5M12 19v-5M16 19v-5M7 5v9h2V5M15 5v9h2V5" /></Stroke>
export const Radio = (p: P) => <Stroke {...p}><circle cx="12" cy="12" r="2" /><path d="M8.5 8.5a5 5 0 0 0 0 7M15.5 8.5a5 5 0 0 1 0 7M5.6 5.6a9 9 0 0 0 0 12.8M18.4 5.6a9 9 0 0 1 0 12.8" /></Stroke>
export const Sparkle = (p: P) => <Stroke {...p}><path d="M12 3.5l1.9 4.6 4.6 1.9-4.6 1.9L12 16.5l-1.9-4.6L5.5 10l4.6-1.9z" /><path d="M18.5 15.5l.8 1.9 1.9.8-1.9.8-.8 1.9-.8-1.9-1.9-.8 1.9-.8z" /></Stroke>
/** Don’t recommend this track. */
export const NoRecommend = (p: P) => <Stroke {...p}><circle cx="12" cy="12" r="8" /><path d="M6.4 6.4l11.2 11.2" /></Stroke>
export const Handle = (p: P) => <Stroke {...p}><path d="M5 9h14M5 15h14" /></Stroke>

/** The playing row's bars, animated while playing. */
export function Bars({ paused }: { paused?: boolean }) {
  return (
    <span className={`bars${paused ? ' paused' : ''}`} aria-label="Playing">
      <span /><span /><span />
    </span>
  )
}

// MARK: Play on
export const PlayOn = (p: P) => <Stroke {...p}><rect x="2.5" y="4" width="13" height="10" rx="1.5" /><path d="M6 18h6M9 14v4" /><rect x="17" y="7" width="4.5" height="13" rx="1.2" /><path d="M19.25 16.5h0" /></Stroke>
export const Browser = (p: P) => <Stroke {...p}><rect x="3" y="4.5" width="18" height="15" rx="2" /><path d="M3 9h18" /><path d="M6 6.8h0M8.3 6.8h0" strokeWidth={2.2} /></Stroke>
export const Computer = (p: P) => <Stroke {...p}><rect x="3" y="4.5" width="18" height="12" rx="1.5" /><path d="M9 20h6M12 16.5V20" /></Stroke>
export const Phone = (p: P) => <Stroke {...p}><rect x="7" y="2.5" width="10" height="19" rx="2.3" /><path d="M11 18.5h2" /></Stroke>
export const Tablet = (p: P) => <Stroke {...p}><rect x="4.5" y="3" width="15" height="18" rx="2" /><path d="M11 18h2" /></Stroke>
export const Speaker = (p: P) => <Stroke {...p}><path d="M4 9.5h3l4.5-4v13l-4.5-4H4z" /><path d="M15.5 9a4 4 0 0 1 0 6M18 6.5a7.5 7.5 0 0 1 0 11" /></Stroke>
/** A device's kind glyph: browser, computer, phone or tablet. */
export function DeviceGlyph({ kind, size = 22 }: { kind: 'Phone' | 'Tablet' | 'Desktop' | 'Web'; size?: number }) {
  return kind === 'Phone' ? <Phone size={size} /> : kind === 'Tablet' ? <Tablet size={size} /> : kind === 'Web' ? <Browser size={size} /> : <Computer size={size} />
}
