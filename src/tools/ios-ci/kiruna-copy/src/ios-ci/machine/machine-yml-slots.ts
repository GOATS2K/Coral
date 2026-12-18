// DockerSlots over machine.yml. The worker follows the file within 5 s. The old count is kept in state.json before
// the file changes, so a crash still gives it back at the next start.
import { existsSync } from 'node:fs';
import { readLaunchers } from '../../worker/machine/machine-config';
import { setLauncher } from '../../worker/machine/machine-cli';
import { loadFile, saveFile } from '../../worker/machine/machine-file';
import type { DockerSlots } from './docker-slots';
import type { StateFile } from './state-file';

export class MachineYmlSlots implements DockerSlots {
  constructor(
    private readonly path: string,
    private readonly state: StateFile,
    private readonly log: (line: string) => void,
  ) {}

  private docker(): number | null {
    // No file: the worker runs its default, and this program writes no new file.
    if (!existsSync(this.path)) return null;
    const launchers = readLaunchers(this.path, process.platform, () => {});
    return launchers?.find((s) => s.kind === 'docker')?.maxParallel ?? null;
  }

  private write(n: number): boolean {
    try {
      const f = loadFile(this.path);
      setLauncher(f.doc, 'docker', String(n));
      saveFile(f, process.env, process.platform);
      return true;
    } catch (err) {
      this.log(`Could not write ${this.path}. ${(err instanceof Error ? err.message : String(err)).split('\n')[0]}`);
      return false;
    }
  }

  lower(): void {
    if (this.state.get().lowered) return;
    const now = this.docker();
    if (now === null || now <= 1) return;
    const lowered = { from: now, to: now - 1 };
    this.state.update({ lowered });
    if (!this.write(lowered.to)) {
      this.state.update({ lowered: null });
      return;
    }
    this.log(`Docker runs at once at ${lowered.to} while the VM runs.`);
  }

  restore(): void {
    const lowered = this.state.get().lowered;
    if (!lowered) return;
    if (this.docker() === lowered.to && this.write(lowered.from))
      this.log(`Docker runs at once back to ${lowered.from}.`);
    this.state.update({ lowered: null });
  }
}
