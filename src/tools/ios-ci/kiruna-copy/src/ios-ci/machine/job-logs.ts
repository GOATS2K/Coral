// One folder of logs per VM: the VM's output and the runner's _diag logs. The newest few stay.
import { mkdirSync, readdirSync, rmSync } from 'node:fs';
import { join } from 'node:path';

const pad = (n: number) => String(n).padStart(2, '0');

/** 20261216-101200 in local time: sorts by time as text. */
export function folderName(at: number): string {
  const d = new Date(at);
  return `${d.getFullYear()}${pad(d.getMonth() + 1)}${pad(d.getDate())}-${pad(d.getHours())}${pad(d.getMinutes())}${pad(d.getSeconds())}`;
}

const JOB_FOLDER = /^\d{8}-\d{6}$/;

export class JobLogs {
  constructor(
    private readonly root: string,
    private readonly keep: number,
  ) {}

  /** A new folder for a VM that starts at `at`; older folders past the newest `keep` go. */
  open(at: number): string {
    const dir = join(this.root, folderName(at));
    mkdirSync(dir, { recursive: true });
    const old = readdirSync(this.root)
      .filter((n) => JOB_FOLDER.test(n))
      .sort()
      .reverse()
      .slice(this.keep);
    for (const name of old) rmSync(join(this.root, name), { recursive: true, force: true });
    return dir;
  }
}
