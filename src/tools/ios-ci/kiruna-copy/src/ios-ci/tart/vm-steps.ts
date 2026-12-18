// One VM's life: clone and start it, check it can't reach the Mac, put the registration in, start the runner, copy
// its logs out, delete it.
import { mkdirSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { fail, ok, type Result } from '../../shared/result';
import {
  BOOT_LIMIT_MS,
  BOOT_TRY_MS,
  CPU,
  DNS_SERVERS,
  GATEWAY_PORTS,
  IMAGE,
  MEMORY_MB,
  REGISTRATION_FILES,
  VM_PREFIX,
  type RegistrationFile,
} from '../config';
import type { Clock } from '../machine/clock';
import { imageRunnerVersion } from '../loop/runner-freshness';
import type { Running, Tart } from './tart';

export type BootFailure = 'image_missing' | 'clone_failed' | 'not_up';

export type NetworkProblem =
  | { kind: 'gateway'; port: number | 'ping' }
  | { kind: 'dns'; servers: string[] }
  | { kind: 'no_gateway' }
  | { kind: 'no_answer' };

/** The listener itself, not run.sh: run.sh turns its exit codes 1 and 5 into 0. 7 needs the variable. */
export const LISTENER_SCRIPT =
  'cd ~/actions-runner && ACTIONS_RUNNER_RETURN_VERSION_DEPRECATED_EXIT_CODE=1 exec ./bin/Runner.Listener run --once';

/** Prints one line per fact; parseNetworkCheck reads them. Our own script, so its lines are a format. */
export const NETWORK_SCRIPT = [
  `gw=$(netstat -rn -f inet | awk '$1=="default"{print $2; exit}')`,
  'echo "gateway $gw"',
  '[ -n "$gw" ] || exit 0',
  'ping -c 1 -t 2 "$gw" >/dev/null 2>&1 && echo "open ping"',
  `for p in ${GATEWAY_PORTS.join(' ')}; do nc -z -G 3 "$gw" "$p" >/dev/null 2>&1 && echo "open $p"; done`,
  `echo "dns $(networksetup -getdnsservers Ethernet | tr '\\n' ' ')"`,
].join('\n');

/** The check's output as a verdict: no port of the gateway open, and DNS exactly the two servers. */
export function parseNetworkCheck(code: number, stdout: string): Result<void, NetworkProblem> {
  const lines = stdout.split('\n').map((l) => l.trim().split(/\s+/));
  const gateway = lines.find((l) => l[0] === 'gateway');
  if (code !== 0 || !gateway) return fail({ kind: 'no_answer' });
  if (!gateway[1]) return fail({ kind: 'no_gateway' });
  const open = lines.find((l) => l[0] === 'open');
  if (open) return fail({ kind: 'gateway', port: open[1] === 'ping' ? 'ping' : Number(open[1]) });
  const dns = lines.find((l) => l[0] === 'dns');
  if (!dns) return fail({ kind: 'no_answer' });
  // Only addresses: with none set, networksetup prints a sentence in their place.
  const servers = dns.slice(1).filter((w) => IPV4.test(w));
  if (servers.join(' ') !== DNS_SERVERS.join(' ')) return fail({ kind: 'dns', servers });
  return ok(undefined);
}

const IPV4 = /^\d{1,3}(\.\d{1,3}){3}$/;
const LOG_NAME = /^[A-Za-z0-9_.-]+\.log$/;
const MAX_LOGS = 20;

export class VmSteps {
  constructor(
    private readonly tart: Tart,
    private readonly clock: Clock,
  ) {}

  /** This program's VMs left by a crash; null when tart did not answer. */
  async oldVms(): Promise<string[] | null> {
    const vms = await this.tart.list();
    return vms ? vms.filter((v) => v.Source === 'local' && v.Name.startsWith(VM_PREFIX)).map((v) => v.Name) : null;
  }

  /** Clones the image and sets its cores and memory. On a failure no VM is left. */
  async create(name: string): Promise<Result<void, BootFailure>> {
    const vms = await this.tart.list();
    if (vms && !vms.some((v) => v.Name === IMAGE)) return fail('image_missing');
    if ((await this.tart.clone(IMAGE, name)).code !== 0) return fail('clone_failed');
    if ((await this.tart.set(name, CPU, MEMORY_MB)).code !== 0) {
      await this.tart.delete(name);
      return fail('clone_failed');
    }
    return ok(undefined);
  }

  /** Starts the VM; its output goes to vm.log in the job's folder. */
  start(name: string, logDir: string): Running {
    return this.tart.run(name, join(logDir, 'vm.log'));
  }

  /** Waits until a command runs in the VM: the time it took, or not_up after 3 minutes or when the VM ended. */
  async waitUp(name: string, run: Running): Promise<Result<number, BootFailure>> {
    const started = this.clock.now();
    while (this.clock.now() - started < BOOT_LIMIT_MS) {
      if (run.code() !== null) break;
      if ((await this.tart.exec(name, 'true', { timeoutMs: 10_000 })).code === 0) return ok(this.clock.now() - started);
      await this.clock.sleep(BOOT_TRY_MS);
    }
    return fail('not_up');
  }

  /** The runner version the image script wrote into the VM; null when it is not there. */
  async runnerVersion(name: string): Promise<string | null> {
    const r = await this.tart.exec(name, 'cat ~/coral-ios-ci-versions.txt', { timeoutMs: 30_000 });
    return r.code === 0 ? imageRunnerVersion(r.stdout) : null;
  }

  async checkNetwork(name: string): Promise<Result<void, NetworkProblem>> {
    const r = await this.tart.exec(name, NETWORK_SCRIPT, { timeoutMs: 60_000 });
    return parseNetworkCheck(r.code, r.stdout);
  }

  /** Copies the registration in over stdin, then starts the runner. Its output goes to the job's runner.log. */
  async startRunner(
    name: string,
    registration: Record<RegistrationFile, Uint8Array>,
    logDir: string,
  ): Promise<Running | null> {
    for (const file of REGISTRATION_FILES) {
      const script = `mkdir -p ~/actions-runner && umask 077 && cat > ~/actions-runner/${file}`;
      if ((await this.tart.exec(name, script, { stdin: registration[file], timeoutMs: 30_000 })).code !== 0)
        return null;
    }
    return this.tart.start(name, LISTENER_SCRIPT, join(logDir, 'runner.log'));
  }

  /** The runner's _diag logs, each cut to its last 5 MB. Names are checked, since the VM ran a job's code. */
  async collectLogs(name: string, logDir: string): Promise<void> {
    const list = await this.tart.exec(name, 'ls -1 ~/actions-runner/_diag 2>/dev/null', { timeoutMs: 30_000 });
    if (list.code !== 0) return;
    const names = list.stdout
      .split('\n')
      .map((n) => n.trim())
      .filter((n) => LOG_NAME.test(n))
      .slice(0, MAX_LOGS);
    if (!names.length) return;
    const dir = join(logDir, 'runner');
    mkdirSync(dir, { recursive: true });
    for (const n of names) {
      const r = await this.tart.exec(name, `tail -c 5000000 ~/actions-runner/_diag/${n}`, { timeoutMs: 60_000 });
      if (r.code === 0) writeFileSync(join(dir, n), r.stdout);
    }
  }

  async remove(name: string, run: Running | null): Promise<void> {
    await this.tart.stop(name, 30);
    if (run && run.code() === null) {
      await Promise.race([run.done, this.clock.sleep(10_000)]);
      if (run.code() === null) run.kill();
    }
    await this.tart.delete(name);
  }
}
