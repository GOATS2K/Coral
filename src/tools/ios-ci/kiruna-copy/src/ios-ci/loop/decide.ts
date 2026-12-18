// One decision per step, from the facts the loop read. Pure: no clock, no I/O. The lines are for the person who
// reads the log.
import { unreachable } from '../../shared/unreachable';
import {
  GITHUB_WAITS_MIN,
  IMAGE_MISSING_WAIT_MS,
  JOB_LIMIT_MS,
  LABEL,
  MIN_FREE_GB,
  NETWORK_OPEN_WAIT_MS,
  NO_JOB_MS,
  POLL_MS,
  REFUSED_WAIT_MS,
  REPO,
  RUNNER_WAITS_MIN,
} from '../config';
import { failureText } from '../github/reporter';
import type { CiJob } from '../github/schemas';
import type { BootFailure, NetworkProblem } from '../tart/vm-steps';
import { listenerEnd } from './listener-end';
import type { Decision, Facts, Hold, HoldReason } from './loop-types';

const MINUTE = 60_000;
const GB = 1024 ** 3;

/** The nth wait of a growing list, in ms; the last one repeats. */
export const growingWait = (minutes: number[], n: number): number => minutes[Math.min(n, minutes.length - 1)] * MINUTE;

const minutesText = (ms: number): string => {
  const m = Math.max(1, Math.round(ms / MINUTE));
  return m === 1 ? '1 minute' : `${m} minutes`;
};

// eslint-disable-next-line max-params -- over the limit when the rule came
const hold = (reason: HoldReason, now: number, waitMs: number, line: string): Hold => ({
  reason,
  until: now + waitMs,
  line,
  untilImageChanges: null,
});

/** An outdated runner waits for a rebuilt image: time does not help. */
const outdated = (imageStamp: number): Hold => ({
  reason: 'runner_outdated',
  until: Infinity,
  line: OUTDATED_LINE,
  untilImageChanges: imageStamp,
});

/** A waiting job of Coral itself (never a fork's) that asks for this runner's label. */
export const waitingJob = (jobs: CiJob[]): CiJob | undefined =>
  jobs.find((j) => j.status === 'queued' && j.headRepo === REPO && j.labels.includes(LABEL));

function idle(f: Extract<Facts, { state: 'idle' }>): Decision {
  if (f.stopAsked) return { kind: 'stop' };
  if (f.freeBytes !== null && f.freeBytes < MIN_FREE_GB * GB) {
    const line = `Only ${Math.floor(f.freeBytes / GB)} GB free. A VM needs ${MIN_FREE_GB} GB. Free some disk.`;
    return { kind: 'hold', hold: hold('disk_low', f.now, POLL_MS, line) };
  }
  if (f.freshness.kind === 'outdated') return { kind: 'hold', hold: outdated(f.imageStamp) };
  if (f.freshness.kind === 'stale')
    return { kind: 'hold', hold: hold('runner_stale', f.now, REFUSED_WAIT_MS, STALE_LINE) };
  if (!f.jobs.ok) {
    const r = f.jobs.reason;
    const retryAt = r.kind === 'status' ? r.retryAt : null;
    const waitMs = retryAt !== null && retryAt > f.now ? retryAt - f.now : growingWait(GITHUB_WAITS_MIN, f.githubFails);
    return {
      kind: 'hold',
      hold: hold('github_down', f.now, waitMs, `${failureText(r)} Trying again in ${minutesText(waitMs)}.`),
    };
  }
  const job = waitingJob(f.jobs.value);
  if (job) return { kind: 'start_vm', jobId: job.id };
  return { kind: 'wait', ms: POLL_MS };
}

export const OUTDATED_LINE = 'The runner is too old for GitHub. Rebuild the image. See the README.';
export const STALE_LINE = 'No job for 14 days. GitHub may have removed the runner. Register it again.';

function vmFailed(now: number, runnerFails: number, what: string): Hold {
  const waitMs = growingWait(RUNNER_WAITS_MIN, runnerFails);
  return hold('vm_failed', now, waitMs, `${what} Trying again in ${minutesText(waitMs)}.`);
}

/** A VM that failed before its job: the hold's line says the problem once, when the loop holds. */
function failed(stopAsked: boolean, h: Hold): Decision {
  if (stopAsked) return { kind: 'clean', after: { kind: 'stop' }, line: h.line, jobRan: false };
  return { kind: 'clean', after: { kind: 'hold', hold: h }, line: null, jobRan: false };
}

function bootLine(reason: BootFailure): string {
  switch (reason) {
    case 'image_missing':
      return 'The image coral-ios-ci is missing. Build it with make-coral-ios-ci.sh.';
    case 'clone_failed':
      return 'Tart could not make the VM.';
    case 'not_up':
      return 'The VM did not start in 3 minutes.';
    default:
      return unreachable(reason);
  }
}

function booting(f: Extract<Facts, { state: 'booting' }>): Decision {
  if (f.boot.ok) {
    if (f.stopAsked) return { kind: 'clean', after: { kind: 'stop' }, line: null, jobRan: false };
    return { kind: 'go_on' };
  }
  const line = bootLine(f.boot.reason);
  const h =
    f.boot.reason === 'image_missing'
      ? hold('image_missing', f.now, IMAGE_MISSING_WAIT_MS, line)
      : vmFailed(f.now, f.runnerFails, line);
  return failed(f.stopAsked, h);
}

export function networkLine(p: NetworkProblem): string {
  switch (p.kind) {
    case 'gateway':
      return p.port === 'ping'
        ? 'Network check failed. The Mac answers to ping.'
        : `Network check failed. The Mac answers on port ${p.port}.`;
    case 'dns':
      return p.servers.length
        ? `Network check failed. DNS is ${p.servers.join(' ')}.`
        : 'Network check failed. The VM has no DNS servers.';
    case 'no_gateway':
      return 'Network check failed. The VM has no gateway.';
    case 'no_answer':
      return 'Network check failed. The VM did not answer.';
    default:
      return unreachable(p);
  }
}

function checking(f: Extract<Facts, { state: 'checking' }>): Decision {
  if (!f.check.ok) {
    return failed(f.stopAsked, hold('network_open', f.now, NETWORK_OPEN_WAIT_MS, networkLine(f.check.reason)));
  }
  if (f.stopAsked) return { kind: 'clean', after: { kind: 'stop' }, line: null, jobRan: false };
  return { kind: 'go_on' };
}

function ended(f: Extract<Facts, { state: 'running' }>, code: number): Decision {
  const end = listenerEnd(code, f.taken !== null);
  const line = `Runner ended with code ${code}.`;
  const after = (h: Hold): Decision => ({ kind: 'clean', after: { kind: 'hold', hold: h }, line, jobRan: false });
  switch (end.kind) {
    case 'done':
      return { kind: 'clean', after: { kind: 'idle' }, line, jobRan: true };
    case 'session_conflict': {
      const waitMs = growingWait(RUNNER_WAITS_MIN, f.runnerFails);
      return after(
        hold(
          'session_conflict',
          f.now,
          waitMs,
          `GitHub has a session for the runner. Trying again in ${minutesText(waitMs)}.`,
        ),
      );
    }
    case 'refused':
      return after(
        hold(
          'runner_refused',
          f.now,
          REFUSED_WAIT_MS,
          'The runner could not sign in. Register it again. See the README.',
        ),
      );
    case 'outdated':
      return after(outdated(f.imageStamp));
    case 'failed':
      return after(vmFailed(f.now, f.runnerFails, `The runner ended with code ${end.code}.`));
    default:
      return unreachable(end);
  }
}

function running(f: Extract<Facts, { state: 'running' }>): Decision {
  if (!f.started) {
    return failed(f.stopAsked, vmFailed(f.now, f.runnerFails, 'Could not copy the registration into the VM.'));
  }
  if (f.exitCode !== null) return ended(f, f.exitCode);
  if (f.stopAsked) return { kind: 'stop_vm', why: 'stopping', line: null };
  if (f.now - f.vmStartedAt >= JOB_LIMIT_MS)
    return { kind: 'stop_vm', why: 'time_limit', line: 'The job passed 60 minutes. Stopping the VM.' };
  const ours = f.jobs?.find((j) => j.runnerName === f.runnerName && j.status === 'in_progress');
  if (ours && ours.headRepo !== REPO)
    return { kind: 'stop_vm', why: 'fork', line: `Job ${ours.id} comes from a fork. Stopping the VM.` };
  if (ours && f.taken !== ours.id)
    return { kind: 'job_seen', jobId: ours.id, line: `Job ${ours.id} runs on the runner.` };
  if (f.taken === null && f.now - f.runnerStartedAt >= NO_JOB_MS)
    return { kind: 'stop_vm', why: 'no_job', line: 'No job reached the runner in 10 minutes. Stopping the VM.' };
  return { kind: 'wait', ms: POLL_MS };
}

function held(f: Extract<Facts, { state: 'held' }>): Decision {
  if (f.stopAsked) return { kind: 'stop' };
  const image = f.hold.untilImageChanges;
  if (image !== null) return image !== f.imageStamp ? { kind: 'go_on' } : { kind: 'wait', ms: POLL_MS };
  return f.now >= f.hold.until ? { kind: 'go_on' } : { kind: 'wait', ms: Math.min(f.hold.until - f.now, POLL_MS) };
}

export function decide(f: Facts): Decision {
  switch (f.state) {
    case 'idle':
      return idle(f);
    case 'held':
      return held(f);
    case 'booting':
      return booting(f);
    case 'checking':
      return checking(f);
    case 'running':
      return running(f);
    default:
      return unreachable(f);
  }
}
