/** 1.8 GB, 620 MB: one decimal below 10. */
export function bytes(n: number) {
  const [v, unit] = n >= 1e9 ? [n / 1e9, 'GB'] : [n / 1e6, 'MB']
  return `${v.toLocaleString('en-GB', { maximumFractionDigits: v < 10 ? 1 : 0 })} ${unit}`
}

/**
 * The offer shown after a music folder is added, before its scan starts, when the folder has more than 1,000 tracks
 * and the server has an NVIDIA card it can use. Yes downloads the files (progress here), then Coral restarts if it
 * must, then the scan starts on the graphics card. No scans on the processor, and the offer never shows again.
 */
export type GpuOfferStep =
  | { step: 'offer'; spaceBytes: number; restart: boolean }
  | { step: 'downloading'; doneBytes: number; totalBytes: number }
  | { step: 'restart'; restarting: boolean }
  | { step: 'failed' }

/** Design only: ?gpuOffer=<step> in a dev build opens the offer at that step with fake data. */
export function designGpuOffer(): GpuOfferStep | null {
  const total = 1_843_000_000
  const pick = import.meta.env.DEV ? new URLSearchParams(location.search).get('gpuOffer') : null
  switch (pick) {
    case 'offer': return { step: 'offer', spaceBytes: 3_200_000_000, restart: false }
    case 'offerRestart': return { step: 'offer', spaceBytes: 3_200_000_000, restart: true }
    case 'downloading': return { step: 'downloading', doneBytes: 620_000_000, totalBytes: total }
    case 'restart': return { step: 'restart', restarting: false }
    case 'restarting': return { step: 'restart', restarting: true }
    case 'failed': return { step: 'failed' }
    default: return null
  }
}
