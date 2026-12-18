// The loop: one step at a time, through the state table. Each step reads its facts, asks decide() and carries the
// decision out. Every state but idle tells Coral busy.
import { dirname } from 'node:path';
import { DAY, RELEASES_EVERY_MS, VM_PREFIX, type Paths } from '../config';
import type { CoralGithub } from '../github/coral-github';
import type { Reporter } from '../github/reporter';
import type { RunnerRelease } from '../github/schemas';
import type { Clock } from '../machine/clock';
import type { Disk } from '../machine/disk';
import type { DockerSlots } from '../machine/docker-slots';
import type { JobLogs } from '../machine/job-logs';
import type { Secrets } from '../machine/secrets';
import type { StateFile } from '../machine/state-file';
import type { ImageOnDisk } from '../tart/image-on-disk';
import type { Running } from '../tart/tart';
import type { VmSteps } from '../tart/vm-steps';
import { unreachable } from '../../shared/unreachable';
import { move } from './ci-states';
import { decide } from './decide';
import type { After, CiStateName, Decision, Hold, HoldReason } from './loop-types';
import { freshness, type Freshness } from './runner-freshness';
import { oneOf } from '../../shared/one-of';

export type CiLoopDeps = {
  vm: VmSteps;
  github: CoralGithub;
  reporter: Reporter;
  slots: DockerSlots;
  disk: Disk;
  clock: Clock;
  state: StateFile;
  logs: JobLogs;
  secrets: Secrets;
  paths: Pick<Paths, 'tart'>;
  /** The image on disk now: its stamp and the runner version in versions.txt. */
  image: () => ImageOnDisk;
  log: (line: string) => void;
  /** Aborted by Ctrl-C or SIGTERM. */
  signal: AbortSignal;
};

type Vm = {
  name: string;
  logDir: string;
  startedAt: number;
  run: Running | null;
  up: boolean;
  listener: Running | null;
  runnerTried: boolean;
  runnerStartedAt: number;
  taken: number | null;
};

/** Holds said each time: their line changes, or each one is a VM that failed. */
const ALWAYS_SAID: readonly HoldReason[] = ['github_down', 'session_conflict', 'vm_failed', 'network_open'];

const fmtDate = (ms: number) =>
  new Date(ms).toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric' });

export class CiLoop {
  private current: CiStateName = 'starting';
  private hold: Hold | null = null;
  private loggedHold: HoldReason | null = null;
  private vm: Vm | null = null;
  private after: After | null = null;
  private githubFails = 0;
  private runnerFails = 0;
  private releases: RunnerRelease[] | null = null;
  private releasesAt = -Infinity;
  private warnedAt = -Infinity;
  private toldUnknown = false;

  constructor(private readonly d: CiLoopDeps) {}

  state(): CiStateName {
    return this.current;
  }

  /** Runs until stopped. */
  async run(): Promise<void> {
    while (await this.step());
  }

  /** One step; false once the loop has stopped. */
  async step(): Promise<boolean> {
    const from = this.current;
    switch (from) {
      case 'starting':
        await this.starting();
        return true;
      case 'idle':
        await this.idle();
        break;
      case 'held':
        await this.held();
        break;
      case 'booting':
        await this.booting();
        break;
      case 'checking':
        await this.checking();
        break;
      case 'running':
        await this.running();
        break;
      case 'cleaning':
        await this.cleaning();
        break;
      case 'stopping':
        await this.d.reporter.report('busy');
        this.d.log('Stopped.');
        return false;
      default:
        return unreachable(from);
    }
    // Idle reports free only from its own step, once it found no job and no reason to hold.
    if (this.current === 'idle' && from !== 'idle') return true;
    if (this.current !== 'stopping') await this.d.reporter.report(this.current === 'idle' ? 'free' : 'busy');
    return true;
  }

  private to(next: CiStateName): void {
    this.current = move(this.current, next);
  }

  private get stopAsked(): boolean {
    return this.d.signal.aborted;
  }

  private sleep(ms: number): Promise<void> {
    return this.d.clock.sleep(ms, this.d.signal);
  }

  private enterHold(h: Hold): void {
    if (h.reason === 'github_down') this.githubFails++;
    if (h.reason === 'session_conflict' || h.reason === 'vm_failed') this.runnerFails++;
    if (h.reason !== this.loggedHold || ALWAYS_SAID.includes(h.reason)) this.d.log(h.line);
    this.loggedHold = h.reason;
    this.hold = h;
    this.to('held');
  }

  private bug(d: Decision): never {
    throw new Error(`ios-ci: ${this.current} cannot ${d.kind}`);
  }

  private async starting(): Promise<void> {
    this.d.slots.restore();
    for (const name of (await this.d.vm.oldVms()) ?? []) {
      await this.d.vm.remove(name, null);
      this.d.log(`Deleted old VM ${name}.`);
    }
    this.d.log('Started. Checks for iOS jobs every 30 s.');
    this.to(this.stopAsked ? 'stopping' : 'idle');
  }

  private async fresh(now: number): Promise<Freshness> {
    if (now - this.releasesAt >= RELEASES_EVERY_MS) {
      const r = await this.d.github.runnerReleases();
      if (r.ok) {
        this.releases = r.value;
        this.releasesAt = now;
      }
    }
    const s = this.d.state.get();
    const aliveAt = Math.max(s.lastJobAt ?? 0, s.createdAt, this.d.secrets.registeredAt);
    const f = freshness({ now, aliveAt, imageVersion: this.imageVersion(), releases: this.releases });
    if (f.kind === 'warn' && now - this.warnedAt >= DAY) {
      this.warnedAt = now;
      this.d.log(`Runner ${f.version} gets no jobs after ${fmtDate(f.deadline)}. Rebuild the image before then.`);
    }
    return f;
  }

  /**
   * The image's runner version: what a VM of this image reported, else versions.txt. Unknown only turns the 63-day
   * check off, said once.
   */
  private imageVersion(): string | null {
    const disk = this.d.image();
    const seen = this.d.state.get().image;
    const version = seen && seen.stamp === disk.stamp ? seen.version : disk.version;
    if (version) this.toldUnknown = false;
    else if (!this.toldUnknown) {
      this.toldUnknown = true;
      this.d.log("The image's runner version is unknown. The 63-day check is off.");
    }
    return version;
  }

  private async idle(): Promise<void> {
    const now = this.d.clock.now();
    const freeBytes =
      (await this.d.disk.freeBytes(this.d.paths.tart)) ?? (await this.d.disk.freeBytes(dirname(this.d.paths.tart)));
    const fresh = await this.fresh(now);
    const jobs = await this.d.github.ciJobs();
    const imageStamp = this.d.image().stamp;
    const d = decide({
      state: 'idle',
      now,
      stopAsked: this.stopAsked,
      imageStamp,
      freeBytes,
      freshness: fresh,
      jobs,
      githubFails: this.githubFails,
    });
    if (jobs.ok) this.githubFails = 0;
    // decide() never gives these in this state.
    if (oneOf(d.kind, ['clean', 'go_on', 'job_seen', 'stop_vm'])) return this.bug(d);
    switch (d.kind) {
      case 'stop':
        return this.to('stopping');
      case 'hold':
        return this.enterHold(d.hold);
      case 'start_vm':
        this.loggedHold = null;
        this.d.log(`Job ${d.jobId} waits. Starting a VM.`);
        return this.to('booting');
      case 'wait':
        this.loggedHold = null;
        return this.sleep(d.ms);
    }
  }

  private async held(): Promise<void> {
    if (!this.hold) throw new Error('ios-ci: held without a hold');
    const d = decide({
      state: 'held',
      now: this.d.clock.now(),
      stopAsked: this.stopAsked,
      hold: this.hold,
      imageStamp: this.d.image().stamp,
    });
    // decide() never gives these in this state.
    if (oneOf(d.kind, ['clean', 'hold', 'job_seen', 'start_vm', 'stop_vm'])) return this.bug(d);
    switch (d.kind) {
      case 'stop':
        return this.to('stopping');
      case 'go_on':
        this.hold = null;
        return this.to('idle');
      case 'wait':
        return this.sleep(d.ms);
    }
  }

  private toCleaning(after: After, line: string | null): void {
    this.after = after;
    if (line) this.d.log(line);
    this.to('cleaning');
  }

  private async booting(): Promise<void> {
    const now = this.d.clock.now();
    const name = `${VM_PREFIX}${Math.floor(now / 1000)}`;
    // A job folder and a delete only for a VM that was cloned, so failed clones push no real job's logs out.
    const created = await this.d.vm.create(name);
    let boot = created.ok ? null : created;
    if (!boot) {
      const vm: Vm = {
        name,
        logDir: this.d.logs.open(now),
        startedAt: now,
        run: null,
        up: false,
        listener: null,
        runnerTried: false,
        runnerStartedAt: now,
        taken: null,
      };
      this.vm = vm;
      this.d.slots.lower();
      vm.run = this.d.vm.start(name, vm.logDir);
      boot = await this.d.vm.waitUp(name, vm.run);
      vm.up = boot.ok;
    }
    if (boot.ok) {
      this.d.log(`VM ${name} is up after ${Math.round(boot.value / 1000)} s.`);
      const version = await this.d.vm.runnerVersion(name);
      if (version) this.d.state.update({ image: { version, stamp: this.d.image().stamp } });
    }
    const d = decide({
      state: 'booting',
      now: this.d.clock.now(),
      stopAsked: this.stopAsked,
      boot,
      runnerFails: this.runnerFails,
    });
    // decide() never gives these in this state.
    if (oneOf(d.kind, ['hold', 'job_seen', 'start_vm', 'stop_vm', 'stop', 'wait'])) return this.bug(d);
    switch (d.kind) {
      case 'go_on':
        return this.to('checking');
      case 'clean':
        return this.toCleaning(d.after, d.line);
    }
  }

  private async checking(): Promise<void> {
    const check = await this.d.vm.checkNetwork(this.vm?.name ?? '');
    const d = decide({ state: 'checking', now: this.d.clock.now(), stopAsked: this.stopAsked, check });
    // decide() never gives these in this state.
    if (oneOf(d.kind, ['hold', 'job_seen', 'start_vm', 'stop_vm', 'stop', 'wait'])) return this.bug(d);
    switch (d.kind) {
      case 'go_on':
        this.d.log('Network check passed.');
        return this.to('running');
      case 'clean':
        return this.toCleaning(d.after, d.line);
    }
  }

  private async running(): Promise<void> {
    const vm = this.vm;
    if (!vm) throw new Error('ios-ci: running without a VM');
    if (!vm.runnerTried) {
      vm.runnerTried = true;
      vm.listener = await this.d.vm.startRunner(vm.name, this.d.secrets.registration, vm.logDir);
      vm.runnerStartedAt = this.d.clock.now();
      if (vm.listener) this.d.log('Runner started.');
    }
    const exitCode = vm.listener?.code() ?? null;
    const read = exitCode === null && vm.listener ? await this.d.github.ciJobs() : null;
    const d = decide({
      state: 'running',
      now: this.d.clock.now(),
      stopAsked: this.stopAsked,
      started: vm.listener !== null,
      vmStartedAt: vm.startedAt,
      runnerStartedAt: vm.runnerStartedAt,
      exitCode,
      jobs: read?.ok ? read.value : null,
      runnerName: this.d.secrets.runnerName,
      taken: vm.taken,
      runnerFails: this.runnerFails,
      imageStamp: this.d.image().stamp,
    });
    // decide() never gives these in this state.
    if (oneOf(d.kind, ['go_on', 'hold', 'start_vm', 'stop'])) return this.bug(d);
    switch (d.kind) {
      case 'clean':
        if (d.jobRan) this.jobRan();
        return this.toCleaning(d.after, d.line);
      case 'stop_vm':
        return this.toCleaning(d.why === 'stopping' ? { kind: 'stop' } : { kind: 'idle' }, d.line);
      case 'job_seen':
        vm.taken = d.jobId;
        this.jobRan();
        this.d.log(d.line);
        return;
      case 'wait':
        await (vm.listener ? Promise.race([vm.listener.done, this.sleep(d.ms)]) : this.sleep(d.ms));
        return;
    }
  }

  private jobRan(): void {
    this.runnerFails = 0;
    this.d.state.update({ lastJobAt: this.d.clock.now() });
  }

  private async cleaning(): Promise<void> {
    const vm = this.vm;
    if (vm) {
      if (vm.up) await this.d.vm.collectLogs(vm.name, vm.logDir);
      if (vm.listener && vm.listener.code() === null) vm.listener.kill();
      await this.d.vm.remove(vm.name, vm.run);
      this.d.log(`VM deleted. Logs in ${vm.logDir}.`);
      this.vm = null;
    }
    this.d.slots.restore();
    const after = this.after ?? { kind: 'idle' };
    this.after = null;
    if (this.stopAsked || after.kind === 'stop') return this.to('stopping');
    if (after.kind === 'hold') return this.enterHold(after.hold);
    this.to('idle');
  }
}
