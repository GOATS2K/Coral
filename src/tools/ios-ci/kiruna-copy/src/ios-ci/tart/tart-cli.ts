// Tart through its CLI. Every argv here is fixed text or a VM name; secrets only ever go to a command's stdin.
import { closeSync, openSync } from 'node:fs';
import { parseJson } from '../../shared/parse';
import { TartListSchema, type TartVm } from './schemas';
import type { Done, ExecOptions, Running, Tart } from './tart';

/** The Mac is cut off: Softnet blocks every packet from the VM to the host. No --dir, so no shared folder. */
export const RUN_ARGS = ['--no-graphics', '--net-softnet-block=out @host'];

const MAX_OUTPUT = 20 * 1024 * 1024;

function running(proc: Bun.Subprocess, fd: number): Running {
  let code: number | null = null;
  const done = proc.exited.then((c) => {
    closeSync(fd);
    return (code = c);
  });
  return { done, code: () => code, kill: () => proc.kill() };
}

export class TartCli implements Tart {
  constructor(
    private readonly log: (line: string) => void,
    private readonly bin = 'tart',
  ) {}

  private async call(args: string[], opts: ExecOptions = {}): Promise<Done> {
    const proc = Bun.spawn([this.bin, ...args], { stdin: opts.stdin ?? 'ignore', stdout: 'pipe', stderr: 'ignore' });
    const timer = opts.timeoutMs ? setTimeout(() => proc.kill(), opts.timeoutMs) : null;
    const stdout = (await new Response(proc.stdout).text()).slice(0, MAX_OUTPUT);
    const code = await proc.exited;
    if (timer) clearTimeout(timer);
    return { code, stdout };
  }

  async list(): Promise<TartVm[] | null> {
    const r = await this.call(['list', '--format', 'json']);
    if (r.code !== 0) return null;
    const parsed = parseJson(TartListSchema, r.stdout);
    if (!parsed.ok) {
      this.log('Tart sent a list it could not read.');
      return null;
    }
    return parsed.value;
  }

  clone(source: string, name: string): Promise<Done> {
    return this.call(['clone', source, name]);
  }

  set(name: string, cpu: number, memoryMb: number): Promise<Done> {
    return this.call(['set', name, '--cpu', String(cpu), '--memory', String(memoryMb)]);
  }

  run(name: string, logPath: string): Running {
    const out = openSync(logPath, 'a');
    return running(Bun.spawn([this.bin, 'run', name, ...RUN_ARGS], { stdin: 'ignore', stdout: out, stderr: out }), out);
  }

  exec(name: string, script: string, opts: ExecOptions = {}): Promise<Done> {
    return this.call(['exec', ...(opts.stdin ? ['-i'] : []), name, 'bash', '-c', script], opts);
  }

  start(name: string, script: string, logPath: string): Running {
    const out = openSync(logPath, 'a');
    return running(
      Bun.spawn([this.bin, 'exec', name, 'bash', '-c', script], { stdin: 'ignore', stdout: out, stderr: out }),
      out,
    );
  }

  stop(name: string, timeoutS: number): Promise<Done> {
    return this.call(['stop', name, '--timeout', String(timeoutS)]);
  }

  delete(name: string): Promise<Done> {
    return this.call(['delete', name]);
  }
}
