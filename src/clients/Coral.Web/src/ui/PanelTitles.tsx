import { useAtom, useAtomValue } from 'jotai'
import { shownMixAtom, upNextPickedAtom } from '../state/tracklist'

/** The title of the panel beside the player. While a mix with a tracklist plays it switches between that and Up next. */
export function PanelTitles() {
  const mix = useAtomValue(shownMixAtom)
  const [picked, pick] = useAtom(upNextPickedAtom)
  if (!mix) return <h2>Up next</h2>
  const upNext = picked === mix.track.id
  return (
    <div className="np-titles">
      <h2><button type="button" aria-pressed={!upNext} onClick={() => pick(null)}>Tracklist</button></h2>
      <h2><button type="button" aria-pressed={upNext} onClick={() => pick(mix.track.id)}>Up next</button></h2>
    </div>
  )
}
