/** 1.8 GB, 620 MB: one decimal below 10. */
export function bytes(n: number) {
  const [v, unit] = n >= 1e9 ? [n / 1e9, 'GB'] : [n / 1e6, 'MB']
  return `${v.toLocaleString('en-GB', { maximumFractionDigits: v < 10 ? 1 : 0 })} ${unit}`
}

/** One file Coral downloads, as the pinned file lists it: what it does, who owns it, where it comes from. */
export type GpuFile = { name: string; does: string; owner: string; source: string; bytes: number }

/** Design only: the Linux list from the plan, with the measured archive sizes. */
export const designGpuFiles: GpuFile[] = [
  { name: 'ONNX Runtime GPU', does: 'Runs the analysis models on the graphics card.', owner: 'Microsoft', source: 'nuget.org', bytes: 245_984_223 },
  { name: 'CUDA Runtime', does: 'Lets programs use the graphics card.', owner: 'NVIDIA', source: 'developer.download.nvidia.com', bytes: 1_487_960 },
  { name: 'cuBLAS', does: 'Does the maths for the models.', owner: 'NVIDIA', source: 'developer.download.nvidia.com', bytes: 838_952_932 },
  { name: 'cuRAND', does: 'Makes random numbers for the models.', owner: 'NVIDIA', source: 'developer.download.nvidia.com', bytes: 86_175_028 },
  { name: 'cuDNN', does: 'Runs the layers of the models.', owner: 'NVIDIA', source: 'developer.download.nvidia.com', bytes: 842_109_024 },
]

/** The file being downloaded: its name, its place in the list, and its own progress. */
export type GpuDownload = { item: string; index: number; count: number; doneBytes: number; totalBytes: number }

export const designGpuDownload: GpuDownload = { item: 'cuBLAS', index: 3, count: 5, doneBytes: 352_000_000, totalBytes: 838_952_932 }

/** "42% · 352 MB of 839 MB" */
export function downloadLine(d: GpuDownload) {
  return `${Math.floor((100 * d.doneBytes) / d.totalBytes)}% · ${bytes(d.doneBytes)} of ${bytes(d.totalBytes)}`
}

/**
 * The offer shown after a music folder is added, before its scan starts, when the folder has more than 1,000 tracks
 * and the server has an NVIDIA card it can use. Yes shows the files (what each does, its owner, where it comes from),
 * Download fetches them (progress here), then Coral restarts if it must, then the scan starts on the graphics card.
 * No scans on the CPU, and the offer never shows again.
 */
export type GpuOfferStep =
  | { step: 'offer'; spaceBytes: number; restart: boolean }
  | { step: 'files'; files: GpuFile[] }
  | { step: 'downloading'; download: GpuDownload }
  | { step: 'restart'; restarting: boolean }
  | { step: 'failed' }

/** Design only: ?gpuOffer=<step> in a dev build opens the offer at that step with fake data. */
export function designGpuOffer(): GpuOfferStep | null {
  const pick = import.meta.env.DEV ? new URLSearchParams(location.search).get('gpuOffer') : null
  switch (pick) {
    case 'offer': return { step: 'offer', spaceBytes: 3_200_000_000, restart: false }
    case 'offerRestart': return { step: 'offer', spaceBytes: 3_200_000_000, restart: true }
    case 'files': return { step: 'files', files: designGpuFiles }
    case 'downloading': return { step: 'downloading', download: designGpuDownload }
    case 'restart': return { step: 'restart', restarting: false }
    case 'restarting': return { step: 'restart', restarting: true }
    case 'failed': return { step: 'failed' }
    default: return null
  }
}
