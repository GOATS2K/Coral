// Two ways GitHub stops giving jobs to the runner: it deletes a runner that has not connected for 14 days, and with
// self-update off it gives none to a runner 63 days after a newer release. Pure: the loop passes the facts.
import { DAY, OUTDATED_DAYS, STALE_DAYS, WARN_DAYS } from '../config';
import type { RunnerRelease } from '../github/schemas';

export type Freshness =
  | { kind: 'ok' }
  | { kind: 'warn'; version: string; deadline: number }
  | { kind: 'outdated'; version: string }
  | { kind: 'stale' };

export type FreshnessInput = {
  now: number;
  /** The newest of: the last job, the state file's start, the registration's copy. */
  aliveAt: number;
  /** The image's runner version; null when versions.txt is missing. */
  imageVersion: string | null;
  /** null before the first read of the releases. */
  releases: RunnerRelease[] | null;
};

const parts = (v: string): number[] => v.split('.').map((n) => Number.parseInt(n, 10) || 0);

/** a > b as dotted versions. */
export function newer(a: string, b: string): boolean {
  const x = parts(a);
  const y = parts(b);
  for (let i = 0; i < Math.max(x.length, y.length); i++) {
    if ((x[i] ?? 0) !== (y[i] ?? 0)) return (x[i] ?? 0) > (y[i] ?? 0);
  }
  return false;
}

/** The day GitHub stops giving jobs to this version: 63 days after the oldest newer release. */
export function deadline(version: string, releases: RunnerRelease[]): number | null {
  const later = releases.filter((r) => newer(r.version, version) && Number.isFinite(r.publishedAt));
  if (!later.length) return null;
  return Math.min(...later.map((r) => r.publishedAt)) + OUTDATED_DAYS * DAY;
}

/** The runner version in versions.txt ("actions runner 2.339.0 ..."); null when there is none. */
export function imageRunnerVersion(text: string): string | null {
  return /^actions runner (\d+(?:\.\d+)+)/m.exec(text)?.[1] ?? null;
}

export function freshness(f: FreshnessInput): Freshness {
  if (f.imageVersion && f.releases) {
    const end = deadline(f.imageVersion, f.releases);
    if (end !== null && f.now >= end) return { kind: 'outdated', version: f.imageVersion };
    if (end !== null && f.now >= end - WARN_DAYS * DAY) return { kind: 'warn', version: f.imageVersion, deadline: end };
  }
  if (f.now - f.aliveAt >= STALE_DAYS * DAY) return { kind: 'stale' };
  return { kind: 'ok' };
}
