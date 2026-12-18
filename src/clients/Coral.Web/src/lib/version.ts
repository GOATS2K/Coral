/**
 * Settings › About: a build's version, commit and the commit's date as one line, "0.2.0 · 4e4eeea · 16 Dec 2026".
 * No Jotai or DOM imports, so the bun unit tests can import it.
 */

export type BuildInfo = { version: string; commit?: string | null; date?: string | null }

/** GET /api/version: the server's build and the newest Coral release (null when unknown or the check is off). */
export type ServerVersion = BuildInfo & { latest?: string | null }

const months = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec']

/** "16 Dec 2026": this computer's day, an English short month on every locale (as Coral.Desktop). */
export function versionDate(iso: string): string | undefined {
  const d = new Date(iso)
  return Number.isNaN(d.getTime()) ? undefined : `${d.getDate()} ${months[d.getMonth()]} ${d.getFullYear()}`
}

/** The version, the short commit and the date; a build without git has the version alone. */
export function versionText(b: BuildInfo): string {
  return [b.version, b.commit?.slice(0, 7), b.date ? versionDate(b.date) : undefined].filter(Boolean).join(' · ')
}

/** The Server row when the server's version can't be read: by the request's status (0: no answer). */
export function versionError(status: number): string {
  if (status === 0) return 'Offline'
  if (status === 404) return 'Older version'
  return 'Unknown'
}

/** "1.2.3" or "v1.2.3" (a "-beta" or "+sha" suffix is dropped) → [1, 2, 3]; anything else → undefined. */
export function parseVersion(text: string | null | undefined): [number, number, number] | undefined {
  const m = text?.trim().match(/^v?(\d+)\.(\d+)\.(\d+)(?:[-+].*)?$/i)
  return m ? [Number(m[1]), Number(m[2]), Number(m[3])] : undefined
}

/** True when `latest` is a higher version than `current` (docs/versioning.md). False when either isn't a version. */
export function isNewer(latest: string | null | undefined, current: string | null | undefined): boolean {
  const a = parseVersion(latest)
  const b = parseVersion(current)
  if (!a || !b) return false
  for (let i = 0; i < 3; i++) if (a[i] !== b[i]) return a[i] > b[i]
  return false
}

/** Settings › About's Server row: the version text, and the newest release when it is newer than the server. */
export type ServerAbout = { text: string; update?: string }

export function serverAbout(v: ServerVersion): ServerAbout {
  return { text: versionText(v), update: v.latest && isNewer(v.latest, v.version) ? v.latest : undefined }
}
