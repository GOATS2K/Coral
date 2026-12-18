// The Coral token and the runner's registration, read once at start from ~/.kiruna/secrets/coral-ios-ci. Owner-only
// files only. Nothing here logs a value; a problem names the file.
import { readFileSync, statSync } from 'node:fs';
import { join } from 'node:path';
import { parseJson } from '../../shared/parse';
import { fail, ok, type Result } from '../../shared/result';
import { unreachable } from '../../shared/unreachable';
import { REGISTRATION_FILES, type Paths, type RegistrationFile } from '../config';
import { RunnerFileSchema } from './schemas';

export type Secrets = {
  token: string;
  runnerName: string;
  registration: Record<RegistrationFile, Uint8Array>;
  /** When the registration was last copied in (ms): a new registration counts as a fresh start. */
  registeredAt: number;
};

export type SecretProblem = { kind: 'missing' | 'open' | 'bad'; path: string };

function readOwnerOnly(path: string): Result<Uint8Array, SecretProblem> {
  let mode: number;
  try {
    mode = statSync(path).mode;
  } catch {
    return fail({ kind: 'missing', path });
  }
  if (mode & 0o077) return fail({ kind: 'open', path });
  return ok(new Uint8Array(readFileSync(path)));
}

export function readSecrets(paths: Pick<Paths, 'token' | 'registration'>): Result<Secrets, SecretProblem> {
  const token = readOwnerOnly(paths.token);
  if (!token.ok) return token;
  const tokenText = new TextDecoder().decode(token.value).trim();
  if (!tokenText) return fail({ kind: 'bad', path: paths.token });
  const registration = {} as Record<RegistrationFile, Uint8Array>;
  for (const name of REGISTRATION_FILES) {
    const file = readOwnerOnly(join(paths.registration, name));
    if (!file.ok) return file;
    registration[name] = file.value;
  }
  const runnerPath = join(paths.registration, '.runner');
  // The runner writes .runner with a byte order mark.
  const parsed = parseJson(RunnerFileSchema, new TextDecoder().decode(registration['.runner']).replace(/^\uFEFF/, ''));
  if (!parsed.ok) return fail({ kind: 'bad', path: runnerPath });
  return ok({
    token: tokenText,
    runnerName: parsed.value.agentName,
    registration,
    registeredAt: statSync(runnerPath).mtimeMs,
  });
}

/** The line for a person: which file, and what to do. */
export function secretProblemLine(p: SecretProblem): string {
  switch (p.kind) {
    case 'missing':
      return `Missing ${p.path}. See the README.`;
    case 'open':
      return `Others can read ${p.path}. Run chmod 600 on it.`;
    case 'bad':
      return `Could not read ${p.path}. See the README.`;
    default:
      return unreachable(p.kind);
  }
}
