import { useAtom, useAtomValue } from 'jotai'
import { trackArtists, trackArtwork } from '../lib/albums'
import { bpmEstimated, trackBpm, valenceEnergyPercent } from '../lib/musicalKey'
import { albumsAtom, keyNotationAtom } from '../state/atoms'
import { trackDetailsAtom } from '../state/dialog'
import { Cover } from './Cover'
import { Dialog } from './Dialog'

/** Track details from a track's menu: key in both notations (the chosen one first), BPM, the three mood scores, valence and energy. */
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
    </Dialog>
  )
}
