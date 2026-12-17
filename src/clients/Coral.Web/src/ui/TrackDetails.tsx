import { useAtom, useAtomValue } from 'jotai'
import { trackArtists, trackArtwork } from '../lib/albums'
import { trackBpm, trackValenceEnergy, valenceEnergyFill } from '../lib/musicalKey'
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
  const mood = track.mood
  const { valence, energy } = trackValenceEnergy(track)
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
        <div className="td-row"><dt>BPM</dt><dd className="num">{bpm ?? 'Unknown'}</dd></div>
      </dl>
      {estimated && <p className="dlg-note">≈ Estimated by Coral.</p>}
      <h3 className="td-label">Mood</h3>
      {mood ? (
        <dl className="td-list">
          {([['Aggressive', mood.aggressive], ['Relaxed', mood.relaxed], ['Happy', mood.happy]] as const).map(([label, v]) => (
            <div key={label} className="td-row">
              <dt>{label}</dt>
              <dd className="num">
                <span className="td-meter" aria-hidden="true"><span style={{ width: `${Math.round(v * 100)}%` }} /></span>
                <span className="td-pct">{Math.round(v * 100)}%</span>
              </dd>
            </div>
          ))}
        </dl>
      ) : <p className="td-empty">Not analysed yet.</p>}
      <h3 className="td-label">Valence and energy</h3>
      {valence != null || energy != null ? (
        <>
          <dl className="td-list">
            {([['Valence', valence], ['Energy', energy]] as const).map(([label, v]) => (
              <div key={label} className="td-row">
                <dt>{label}</dt>
                <dd className="num">
                  {v == null ? 'Unknown' : (
                    <>
                      <span className="td-meter" aria-hidden="true"><span style={{ width: `${valenceEnergyFill(v)}%` }} /></span>
                      <span className="td-pct">{v.toFixed(1)}</span>
                    </>
                  )}
                </dd>
              </div>
            ))}
          </dl>
          <p className="dlg-note">From 1 to 9.</p>
        </>
      ) : <p className="td-empty">Not analysed yet.</p>}
    </Dialog>
  )
}
