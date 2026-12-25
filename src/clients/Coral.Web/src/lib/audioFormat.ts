import type { Schemas } from '../api/client'

const losslessCodecs = new Set(['flac', 'alac', 'pcm', 'wav', 'aiff', 'wavpack', 'ape', 'dsd', 'wmalossless'])

export function isLossless(codec: string | null | undefined) {
  return losslessCodecs.has(codec?.toLowerCase() ?? '')
}

const names: Record<string, string> = { opus: 'Opus', vorbis: 'Vorbis', wavpack: 'WavPack', wmalossless: 'WMA' }

/** Track details' File rows for a stored file's format. A value Coral doesn't know (null or 0) gives no row. */
export function formatRows(f: Schemas['AudioFormatDto']): [label: string, value: string][] {
  const codec = f.codec?.toLowerCase()
  const rows: [string, string | false | undefined][] = [
    ['Format', codec && `${names[codec] ?? codec.toUpperCase()} · ${isLossless(codec) ? 'Lossless' : 'Lossy'}`],
    ['Bitrate', f.bitrate > 0 && `${f.bitrate.toLocaleString('en-GB')} kbps`],
    ['Sample rate', f.sampleRate > 0 && `${(f.sampleRate / 1000).toLocaleString('en-GB', { maximumFractionDigits: 1 })}kHz`],
    ['Bit depth', !!f.bitDepth && `${f.bitDepth}-bit`],
    ['Channels', !!f.channels && (f.channels === 1 ? 'Mono' : f.channels === 2 ? 'Stereo' : `${f.channels}`)],
  ]
  return rows.filter((r): r is [string, string] => !!r[1])
}
