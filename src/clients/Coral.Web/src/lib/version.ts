/**
 * Settings › About: a build's version, commit and the commit's date as one line, "0.2.0 · 4e4eeea · 16 Dec 2026".
 * No Jotai or DOM imports, so the bun unit tests can import it.
 */

export type BuildInfo = { version: string; commit?: string | null; date?: string | null }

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
