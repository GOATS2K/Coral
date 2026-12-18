// The kiruna worker's machine.yml, as far as ios-ci needs it: the Docker slot count. The worker re-reads the file
// within 5 s, so the file is the contract. The count is `launchers.docker`, or `runners.docker` under the old name.
import { readFileSync, renameSync, statSync, writeFileSync } from 'node:fs';
import { homedir } from 'node:os';
import { join } from 'node:path';
import { isMap, parseDocument } from 'yaml';

/** The worker's count when the file has no launchers block. */
export const DEFAULT_DOCKER = 2;

/** `KIRUNA_MACHINE_CONFIG`, or ~/.kiruna/machine.yml. A leading `~` is expanded. */
export function machinePath(env: Record<string, string | undefined> = process.env): string {
  const set = env.KIRUNA_MACHINE_CONFIG;
  if (!set) return join(homedir(), '.kiruna', 'machine.yml');
  if (set === '~') return homedir();
  return set.startsWith('~/') ? join(homedir(), set.slice(2)) : set;
}

const isRecord = (v: unknown): v is Record<string, unknown> => typeof v === 'object' && v !== null && !Array.isArray(v);

/** The block that holds the count: `launchers`, else the old `runners`, else none. */
function blockKey(has: (key: string) => boolean): 'launchers' | 'runners' | null {
  if (has('launchers')) return 'launchers';
  if (has('runners')) return 'runners';
  return null;
}

/**
 * The Docker slot count in the file. Null when the file is missing or not valid YAML, when Docker is `off`, or when
 * the block has no usable `docker` value. A file with no launchers block gives the worker's default.
 */
export function readDockerSlots(path: string): number | null {
  let raw: string;
  try {
    raw = readFileSync(path, 'utf8');
  } catch {
    return null;
  }
  let parsed: unknown;
  try {
    parsed = Bun.YAML.parse(raw);
  } catch {
    return null;
  }
  // An empty file is a file with no keys.
  if (parsed === null || parsed === undefined) return DEFAULT_DOCKER;
  if (!isRecord(parsed)) return null;
  const key = blockKey((k) => k in parsed);
  if (!key) return DEFAULT_DOCKER;
  const block = parsed[key];
  if (!isRecord(block)) return null;
  const docker = block.docker;
  if (typeof docker === 'number' && Number.isInteger(docker) && docker >= 0) return docker;
  if (typeof docker === 'string' && /^\d+$/.test(docker.trim())) return Number(docker.trim());
  return null;
}

/**
 * Sets the Docker slot count, at the key the file already uses. Comments and every other key stay as they are.
 * Throws on a missing file, invalid YAML or a file that is not a map. Writes `<path>.tmp`, then renames it over the
 * file, so the worker never reads half a file.
 */
export function setDockerSlots(path: string, n: number): void {
  if (!Number.isInteger(n) || n < 0) throw new Error(`Docker count must be a whole number, got ${n}.`);
  const raw = readFileSync(path, 'utf8');
  const doc = parseDocument(raw);
  if (doc.errors.length) throw new Error(`${path} is not valid YAML. ${doc.errors[0]?.message ?? ''}`.trim());
  if (doc.contents !== null && !isMap(doc.contents)) throw new Error(`${path} is not a YAML map.`);
  const key = blockKey((k) => doc.has(k)) ?? 'launchers';
  doc.setIn([key, 'docker'], n);
  const tmp = `${path}.tmp`;
  writeFileSync(tmp, doc.toString(), { mode: statSync(path).mode & 0o777 });
  renameSync(tmp, path);
}
