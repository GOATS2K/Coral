// The Tart CLI as ios-ci uses it. Tests use a fake; TartCli runs the real one.
import type { TartVm } from './schemas';

export type Done = { code: number; stdout: string };

/** A process that runs on, like `tart run` or the runner in the VM. */
export interface Running {
  /** Resolves with the exit code. */
  done: Promise<number>;
  /** The exit code once it ended; null while it runs. */
  code(): number | null;
  kill(): void;
}

export type ExecOptions = {
  /** Sent to the command's stdin. The only way a secret goes into a VM. */
  stdin?: Uint8Array;
  timeoutMs?: number;
};

export interface Tart {
  /** The VMs and images Tart has; null when tart did not answer with a list. */
  list(): Promise<TartVm[] | null>;
  clone(source: string, name: string): Promise<Done>;
  set(name: string, cpu: number, memoryMb: number): Promise<Done>;
  /** Starts the VM with Softnet blocking the Mac and no shared folder. Its output goes to logPath. */
  run(name: string, logPath: string): Running;
  /** Runs a bash script in the VM and waits for it. */
  exec(name: string, script: string, opts?: ExecOptions): Promise<Done>;
  /** Runs a bash script in the VM that runs on. Its output goes to logPath. */
  start(name: string, script: string, logPath: string): Running;
  stop(name: string, timeoutS: number): Promise<Done>;
  delete(name: string): Promise<Done>;
}
