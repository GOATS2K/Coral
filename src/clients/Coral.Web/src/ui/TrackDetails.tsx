import { useQuery } from '@tanstack/react-query'
import { useAtom, useAtomValue } from 'jotai'
import { api, get, type Track } from '../api/client'
import { keys } from '../api/queries'
import { trackArtists, trackArtwork } from '../lib/albums'
import { formatRows } from '../lib/audioFormat'
import { bytes } from '../lib/gpu'
import { bpmEstimated, trackBpm, valenceEnergyPercent } from '../lib/musicalKey'
import { albumsAtom, keyNotationAtom } from '../state/atoms'
import { trackDetailsAtom } from '../state/dialog'
import { Cover } from './Cover'
import { Dialog } from './Dialog'

/** Track details from a track's menu: key in both notations (the chosen one first), BPM, the three mood scores, valence, energy and the file. */
export function TrackDetailsDialog() {
  const [track, setTrack] = useAtom(trackDetailsAtom)
  const albums = useAtomValue(albumsAtom)
  const notation = useAtomValue(keyNotationAtom)
  if (!track) return null
  const close = () => setTrack(null)
  const key = track.key
  const estimated = key?.source === 'Estimated'
  const keyText = key ? (notation === 'camelot' ? `${key.camelot} · ${key.name}` : `${key.name} · ${key.camelot}`) : 'Unknown'
  const bpm = trackBpm(track)
  const bpmGuess = bpm !== null && bpmEstimated(track)
  const mood = track.mood
  const { valence, energy } = track
  // Each row as a percent: the moods are 0 to 1; valence and energy are their place on the 1 to 9 scale.
  const scores: [string, number][] = [
    ...(mood ? [['Aggressive', mood.aggressive], ['Relaxed', mood.relaxed], ['Happy', mood.happy]] as [string, number][] : [])
      .map(([label, v]): [string, number] => [label, Math.round(v * 100)]),
    ...(valence != null ? [['Valence', valenceEnergyPercent(valence)]] as [string, number][] : []),
    ...(energy != null ? [['Energy', valenceEnergyPercent(energy)]] as [string, number][] : []),
  ]
  return (
    <Dialog title="Track details" onClose={close} onCancel={close} className="track-details">
      <div className="td-head">
        <Cover artwork={trackArtwork(track, albums)} alt="" size="small" className="td-art" />
        <span className="td-title">
          <b className="ell">{track.title}</b>
          <span className="ell">{trackArtists(track)}</span>
        </span>
      </div>
      <div className="td-scroll">
        <dl className="td-list">
          <div className="td-row"><dt>Key</dt><dd className="num">{estimated ? `≈ ${keyText}` : keyText}</dd></div>
          <div className="td-row"><dt>BPM</dt><dd className="num">{bpm === null ? 'Unknown' : bpmGuess ? `≈ ${bpm}` : bpm}</dd></div>
        </dl>
        {(estimated || bpmGuess) && <p className="dlg-note">≈ Estimated by Coral.</p>}
        <h3 className="td-label">Mood</h3>
        {scores.length ? (
          <dl className="td-list">
            {scores.map(([label, pct]) => (
              <div key={label} className="td-row">
                <dt>{label}</dt>
                <dd className="num">
                  <span className="td-meter" aria-hidden="true"><span style={{ width: `${pct}%` }} /></span>
                  <span className="td-pct">{pct}%</span>
                </dd>
              </div>
            ))}
          </dl>
        ) : <p className="td-empty">Not analysed yet.</p>}
        <FileSection track={track} />
      </div>
    </Dialog>
  )
}

/**
 * The format comes with the track, so it shows at once. The size, MD5 (FLAC files), filename and folder (admins) follow
 * from the server, and are left out when it can't answer.
 */
function FileSection({ track }: { track: Track }) {
  const { data: file } = useQuery({
    queryKey: keys.trackFile(track.id),
    queryFn: () => get(api.GET('/api/tracks/{trackId}/file-info', { params: { path: { trackId: track.id } } })),
  })
  const rows = formatRows(track.format)
  if (file && file.sizeInBytes > 0) rows.push(['Size', bytes(file.sizeInBytes)])
  const names = file ? [['Audio MD5', file.audioMd5], ['Filename', file.fileName], ['Folder', file.folder]].filter(([, v]) => v) : []
  if (!rows.length && !names.length) return null
  return (
    <>
      <h3 className="td-label">File</h3>
      <dl className="td-list">
        {rows.map(([label, value]) => <div key={label} className="td-row"><dt>{label}</dt><dd>{value}</dd></div>)}
        {names.map(([label, value]) => <div key={label} className="td-row td-long"><dt>{label}</dt><dd>{value}</dd></div>)}
      </dl>
    </>
  )
}
