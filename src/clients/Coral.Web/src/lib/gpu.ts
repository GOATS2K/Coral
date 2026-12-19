import { useState } from 'react'
import { api, get, type Schemas } from '../api/client'
import { keys, queryClient } from '../api/queries'
import { useServer } from './hooks'

/** The NVIDIA GPU files (GET /api/gpu, admins only). */
export type GpuStatus = Schemas['GpuStatusDto']
export type GpuFile = Schemas['GpuFileDto']
export type GpuDownload = Schemas['GpuDownloadDto']

/** 1.8 GB, 620 MB: one decimal below 10. */
export function bytes(n: number) {
  const [v, unit] = n >= 1e9 ? [n / 1e9, 'GB'] : [n / 1e6, 'MB']
  return `${v.toLocaleString('en-GB', { maximumFractionDigits: v < 10 ? 1 : 0 })} ${unit}`
}

/** "41% · 352 MB of 839 MB" */
export function downloadLine(d: GpuDownload) {
  return `${Math.floor((100 * d.doneBytes) / Math.max(1, d.totalBytes))}% · ${bytes(d.doneBytes)} of ${bytes(d.totalBytes)}`
}

/** The archive being downloaded; before the first progress, the first archive at 0. */
export function currentDownload(s: GpuStatus): GpuDownload | null {
  if (s.download) return s.download
  const first = s.files[0]
  return first ? { item: first.title, index: 1, count: s.files.length, doneBytes: 0, totalBytes: first.bytes } : null
}

const loadGpu = () => get(api.GET('/api/gpu'))

/** The status; read every second while it downloads. */
export function useGpu(enabled = true) {
  const [downloading, setDownloading] = useState(false)
  const status = useServer(keys.gpu, loadGpu, { enabled, refetchInterval: downloading ? 1000 : false })
  const now = status.data?.state === 'Downloading'
  if (now !== downloading) setDownloading(now)
  return status
}

const invalidate = (queryKey: readonly unknown[]) => queryClient.invalidateQueries({ queryKey })
const refresh = () => invalidate(keys.gpu)

/** Puts a status read with probeGpu in the cache, so every reader sees it at once. */
export const showGpuStatus = (status: GpuStatus) => queryClient.setQueryData(keys.gpu, status)

export async function startDownload() {
  await get(api.POST('/api/gpu/download'))
  queryClient.setQueryData<GpuStatus | null>(keys.gpu, (old) => old && { ...old, state: 'Downloading', download: null })
  await refresh()
}

export async function cancelDownload() {
  await get(api.POST('/api/gpu/cancel'))
  await refresh()
}

export async function removeFiles() {
  await get(api.DELETE('/api/gpu'))
  await refresh()
}

/** No to the offer: the held scans start on the CPU, and Coral doesn't ask again. */
export async function declineOffer() {
  await get(api.POST('/api/gpu/offer/decline'))
  await Promise.all([refresh(), invalidate(keys.musicFolders)])
}

export async function restartServer() {
  await get(api.POST('/api/gpu/restart'))
}

/**
 * GET /api/gpu with plain fetch, or null while the server can't be reached: it is restarting, and the app's own
 * client would show the offline card meanwhile.
 */
export async function probeGpu(): Promise<GpuStatus | null> {
  try {
    const r = await fetch('/api/gpu', { credentials: 'include', cache: 'no-store' })
    return r.ok ? (await r.json()) as GpuStatus : null
  } catch {
    return null
  }
}
