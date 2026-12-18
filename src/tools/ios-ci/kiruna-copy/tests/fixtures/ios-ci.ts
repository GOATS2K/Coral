// Fakes for ios-ci: Tart, GitHub, the disk and a clock that moves on at once. Nothing here waits for real.
import { mkdtempSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { IMAGE, LABEL, REPO, VARIABLE, pathsFor } from '../../src/ios-ci/config';
import type { CoralGithub } from '../../src/ios-ci/github/coral-github';
import { Reporter } from '../../src/ios-ci/github/reporter';
import type { CiJob, GithubFailure, RunnerRelease } from '../../src/ios-ci/github/schemas';
import { CiLoop } from '../../src/ios-ci/loop/ci-loop';
import type { CiStateName } from '../../src/ios-ci/loop/loop-types';
import type { Clock } from '../../src/ios-ci/machine/clock';
import type { Disk } from '../../src/ios-ci/machine/disk';
import { JobLogs } from '../../src/ios-ci/machine/job-logs';
import { MachineYmlSlots } from '../../src/ios-ci/machine/machine-yml-slots';
import type { Secrets } from '../../src/ios-ci/machine/secrets';
import { StateFile } from '../../src/ios-ci/machine/state-file';
import { RUN_ARGS } from '../../src/ios-ci/tart/tart-cli';
import type { Done, ExecOptions, Running, Tart } from '../../src/ios-ci/tart/tart';
import { LISTENER_SCRIPT, NETWORK_SCRIPT, VmSteps } from '../../src/ios-ci/tart/vm-steps';
import type { ImageOnDisk } from '../../src/ios-ci/tart/image-on-disk';
import type { TartVm } from '../../src/ios-ci/tart/schemas';
import { fail, ok, type Result } from '../../src/shared/result';

export const START = Date.UTC(2026, 11, 16, 10, 0, 0);
export const GB = 1024 ** 3;

export class FakeClock implements Clock {
  constructor(public t = START) {}
  now(): number {
    return this.t;
  }
  sleep(ms: number, signal?: AbortSignal): Promise<void> {
    if (!signal?.aborted) this.t += Math.max(0, ms);
    return Promise.resolve();
  }
}

export class FakeDisk implements Disk {
  constructor(public free: number | null = 100 * GB) {}
  freeBytes(): Promise<number | null> {
    return Promise.resolve(this.free);
  }
}

/** A process whose exit code comes from a function of the clock. */
class FakeRunning implements Running {
  done = new Promise<number>(() => {});
  killed = false;
  constructor(private readonly codeNow: () => number | null) {}
  code(): number | null {
    return this.killed ? 137 : this.codeNow();
  }
  kill(): void {
    this.killed = true;
  }
}

export type Call = { cmd: string; args: string[]; stdin?: Uint8Array };

export const GOOD_NETWORK = 'gateway 192.168.64.1\ndns 1.1.1.1 1.0.0.1 \n';

export class FakeTart implements Tart {
  calls: Call[] = [];
  vms = new Map<string, string>([[IMAGE, 'local']]);
  stopped = new Set<string>();
  maxLive = 0;
  /** Tries of `true` before the VM answers. */
  upAfterTries = 2;
  network = GOOD_NETWORK;
  /** The listener's exit: code after ms, or never (null). */
  listener: { code: number; afterMs: number } | null = { code: 0, afterMs: 5 * 60_000 };
  copyCode = 0;
  setCode = 0;
  /** ~/coral-ios-ci-versions.txt in the VM; null when the image has none. */
  vmVersions: string | null =
    'image coral-ios-ci built 2026-12-01\nactions runner 2.339.0 (sha256 abc, not registered)\n';
  private tries = 0;

  constructor(private readonly clock: FakeClock) {}

  private live(): number {
    return [...this.vms.keys()].filter((n) => n !== IMAGE && !n.startsWith('other')).length;
  }
  private done(code = 0, stdout = ''): Promise<Done> {
    return Promise.resolve({ code, stdout });
  }

  list(): Promise<TartVm[] | null> {
    this.calls.push({ cmd: 'list', args: [] });
    return Promise.resolve([...this.vms].map(([Name, Source]) => ({ Name, Source })));
  }
  clone(source: string, name: string): Promise<Done> {
    this.calls.push({ cmd: 'clone', args: [source, name] });
    this.vms.set(name, 'local');
    this.maxLive = Math.max(this.maxLive, this.live());
    this.tries = 0;
    return this.done();
  }
  set(name: string, cpu: number, memoryMb: number): Promise<Done> {
    this.calls.push({ cmd: 'set', args: [name, '--cpu', String(cpu), '--memory', String(memoryMb)] });
    return this.done(this.setCode);
  }
  run(name: string): Running {
    this.calls.push({ cmd: 'run', args: [name, ...RUN_ARGS] });
    return new FakeRunning(() => (this.stopped.has(name) ? 0 : null));
  }
  exec(name: string, script: string, opts: ExecOptions = {}): Promise<Done> {
    this.calls.push({ cmd: 'exec', args: [name, script], stdin: opts.stdin });
    if (script === 'true') return this.done(++this.tries > this.upAfterTries ? 0 : 1);
    if (script === NETWORK_SCRIPT) return this.done(0, this.network);
    if (script.startsWith('mkdir -p ~/actions-runner')) return this.done(this.copyCode);
    if (script.startsWith('ls -1'))
      return this.done(0, 'Runner_20261216.log\nWorker_20261216.log\n../evil.log\npages\n');
    if (script.startsWith('tail -c')) return this.done(0, 'runner log\n');
    if (script === 'cat ~/coral-ios-ci-versions.txt')
      return this.vmVersions === null ? this.done(1) : this.done(0, this.vmVersions);
    return this.done(1);
  }
  start(name: string, script: string): Running {
    this.calls.push({ cmd: 'start', args: [name, script] });
    const at = this.clock.now();
    const l = this.listener;
    return new FakeRunning(() =>
      this.stopped.has(name) ? 1 : l && this.clock.now() - at >= l.afterMs ? l.code : null,
    );
  }
  stop(name: string): Promise<Done> {
    this.calls.push({ cmd: 'stop', args: [name] });
    this.stopped.add(name);
    return this.done();
  }
  delete(name: string): Promise<Done> {
    this.calls.push({ cmd: 'delete', args: [name] });
    this.vms.delete(name);
    return this.done();
  }
  clones(): string[] {
    return this.calls.filter((c) => c.cmd === 'clone').map((c) => c.args[1]);
  }
}

export class FakeGithub implements CoralGithub {
  jobs: CiJob[] | GithubFailure = [];
  variables: string[] = [];
  variableFails: GithubFailure | null = null;
  releases: RunnerRelease[] = [];
  jobReads = 0;

  ciJobs(): Promise<Result<CiJob[], GithubFailure>> {
    this.jobReads++;
    return Promise.resolve(Array.isArray(this.jobs) ? ok(this.jobs) : fail(this.jobs));
  }
  setVariable(_name: string, value: string): Promise<Result<void, GithubFailure>> {
    if (this.variableFails) return Promise.resolve(fail(this.variableFails));
    this.variables.push(value);
    return Promise.resolve(ok(undefined));
  }
  runnerReleases(): Promise<Result<RunnerRelease[], GithubFailure>> {
    return Promise.resolve(ok(this.releases));
  }
  /** The states reported, in order, without repeats. */
  reported(): string[] {
    return this.variables.map((v) => v.split(' ')[0]).filter((s, i, a) => i === 0 || a[i - 1] !== s);
  }
}

export const job = (over: Partial<CiJob> = {}): CiJob => ({
  id: 4711,
  runId: 99,
  status: 'queued',
  labels: ['self-hosted', LABEL],
  runnerName: null,
  headRepo: REPO,
  ...over,
});

export const TOKEN = 'github_pat_SECRETVALUE';
export const CREDS = 'credentials-SECRET-bytes';

export function secrets(registeredAt = START - 1000): Secrets {
  const enc = (s: string) => new TextEncoder().encode(s);
  return {
    token: TOKEN,
    runnerName: 'satellite',
    registration: {
      '.runner': enc('{"agentName":"satellite"}'),
      '.credentials': enc(CREDS),
      '.credentials_rsaparams': enc('rsa-SECRET'),
    },
    registeredAt,
  };
}

export type Rig = {
  loop: CiLoop;
  tart: FakeTart;
  github: FakeGithub;
  disk: FakeDisk;
  clock: FakeClock;
  state: StateFile;
  lines: string[];
  home: string;
  machineYml: string;
  stop: AbortController;
  /** The image on disk: a test changes it to play a rebuild. */
  image: ImageOnDisk;
  /** Steps until the state is reached; throws after max steps. */
  until(state: CiStateName, max?: number): Promise<void>;
  steps(n: number): Promise<void>;
  /** A new loop over the same files, as after a restart. */
  restart(): CiLoop;
};

export function rig(opts: { yml?: string; clock?: FakeClock } = {}): Rig {
  const home = mkdtempSync(join(tmpdir(), 'ios-ci-'));
  const paths = pathsFor(home);
  const machineYml = join(home, 'machine.yml');
  writeFileSync(machineYml, opts.yml ?? '# the Mac\nlaunchers:\n  docker: 2\n');
  const clock = opts.clock ?? new FakeClock();
  const tart = new FakeTart(clock);
  const github = new FakeGithub();
  const disk = new FakeDisk();
  const lines: string[] = [];
  const log = (l: string) => lines.push(l);
  const stop = new AbortController();
  const state = new StateFile(paths.state, clock.now(), log);
  const make = () =>
    new CiLoop({
      vm: new VmSteps(tart, clock),
      github,
      reporter: new Reporter({ github, clock, variable: VARIABLE, log }),
      slots: new MachineYmlSlots(machineYml, state, log),
      disk,
      clock,
      state,
      logs: new JobLogs(paths.jobs, 20),
      secrets: secrets(),
      paths,
      image: () => ({ ...r.image }),
      log,
      signal: stop.signal,
    });
  const r: Rig = {
    loop: make(),
    tart,
    github,
    disk,
    clock,
    state,
    lines,
    home,
    machineYml,
    stop,
    image: { stamp: 1, version: '2.339.0' },
    async until(s, max = 200) {
      for (let i = 0; i < max; i++) {
        if (r.loop.state() === s) return;
        if (!(await r.loop.step())) break;
      }
      if (r.loop.state() !== s) throw new Error(`never reached ${s}; at ${r.loop.state()}`);
    },
    async steps(n) {
      for (let i = 0; i < n; i++) await r.loop.step();
    },
    restart() {
      r.loop = make();
      return r.loop;
    },
  };
  return r;
}

export { LISTENER_SCRIPT, NETWORK_SCRIPT };
