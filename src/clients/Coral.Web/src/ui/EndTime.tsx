import { useAtom } from 'jotai'
import { duration } from '../lib/format'
import { seekBarTimeAtom } from '../state/atoms'

/** The time at the right end of the seek bar. A click switches between the time left and the total time. */
export function EndTime({ position, length, width }: { position: number; length: number; width?: number }) {
  const [time, setTime] = useAtom(seekBarTimeAtom)
  const total = time === 'total'
  const label = total ? 'Show the time left' : 'Show the total time'
  return (
    <button className="end-time num" style={{ width }} title={label} aria-label={label} onClick={() => setTime(total ? 'remaining' : 'total')}>
      {total ? duration(length) : `-${duration(Math.max(0, length - position))}`}
    </button>
  )
}
