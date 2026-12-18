// state.json: the lowered Docker count and the last job's time, kept across crashes and restarts.
import { existsSync, mkdirSync, readFileSync, renameSync, writeFileSync } from 'node:fs';
import { dirname } from 'node:path';
import { parseJson } from '../../shared/parse';
import { CiStateSchema, type CiState } from './schemas';

export class StateFile {
  private state: CiState;

  constructor(
    private readonly path: string,
    now: number,
    log: (line: string) => void,
  ) {
    this.state = { lowered: null, lastJobAt: null, createdAt: now, image: null };
    if (!existsSync(path)) return;
    const parsed = parseJson(CiStateSchema, readFileSync(path, 'utf8'));
    if (parsed.ok) this.state = parsed.value;
    else log(`Could not read ${path}. Starting a new one.`);
  }

  get(): CiState {
    return { ...this.state };
  }

  update(change: Partial<CiState>): void {
    this.state = { ...this.state, ...change };
    mkdirSync(dirname(this.path), { recursive: true });
    const tmp = `${this.path}.tmp`;
    writeFileSync(tmp, JSON.stringify(this.state, null, 2));
    renameSync(tmp, this.path);
  }
}
