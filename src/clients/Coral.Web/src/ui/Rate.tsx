import { usePlayingRating } from '../lib/ratings'
import * as I from './icons'

/**
 * Like / Dislike for the playing track, while it plays from More like this, ∞ autoplay or a radio.
 * The chosen one is filled in the accent text colour; clicking it again clears the rating.
 */
export function RateButtons({ size = 18, large = false }: { size?: number; large?: boolean }) {
  const { rateable, rating, rate } = usePlayingRating()
  if (!rateable) return null
  const button = (r: 'Up' | 'Down', label: string) => (
    <button className={`ib ${large ? 'lg' : 'dim'}`} aria-label={label} aria-pressed={rating === r}
      onClick={() => rate(rating === r ? null : r)}>
      {r === 'Up' ? <I.ThumbUp size={size} filled={rating === r} /> : <I.ThumbDown size={size} filled={rating === r} />}
    </button>
  )
  return (
    <div className="rate" role="group" aria-label="Rate this track">
      {button('Down', 'Dislike')}
      {button('Up', 'Like')}
    </div>
  )
}
