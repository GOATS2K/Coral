// The loop's states, the reasons it holds, and the decisions a step can make.
import type { Result } from '../../shared/result';
import type { CiJob, GithubFailure } from '../github/schemas';
import type { BootFailure, NetworkProblem } from '../tart/vm-steps';
import type { Freshness } from './runner-freshness';

export const CI_STATES = [
  'starting',
  'idle',
  'held',
  'booting',
  'checking',
  'running',
  'cleaning',
  'stopping',
] as const;
export type CiStateName = (typeof CI_STATES)[number];

/** Why the Mac takes no job for a while. Coral sees busy. */
export const HOLD_REASONS = [
  'disk_low',
  'github_down',
  'session_conflict',
  'runner_refused',
  'runner_outdated',
  'runner_stale',
  'network_open',
  'image_missing',
  'vm_failed',
] as const;
export type HoldReason = (typeof HOLD_REASONS)[number];

/** untilImageChanges: the hold ends when the image's stamp is no longer this one, and not by time. */
export type Hold = { reason: HoldReason; until: number; line: string; untilImageChanges: number | null };

/** Why a running VM is stopped before the runner ends. */
export type StopWhy = 'no_job' | 'fork' | 'time_limit' | 'stopping';

/** Where the loop goes once the VM is gone. */
export type After = { kind: 'idle' } | { kind: 'hold'; hold: Hold } | { kind: 'stop' };

export type Decision =
  | { kind: 'wait'; ms: number }
  | { kind: 'start_vm'; jobId: number }
  | { kind: 'hold'; hold: Hold }
  | { kind: 'go_on' }
  /** line: null when the user asked to stop; main says so. */
  | { kind: 'stop_vm'; why: StopWhy; line: string | null }
  | { kind: 'job_seen'; jobId: number; line: string }
  | { kind: 'clean'; after: After; line: string | null; jobRan: boolean }
  | { kind: 'stop' };

type Base = { now: number; stopAsked: boolean };

export type Facts =
  | (Base & {
      state: 'idle';
      /** The image's stamp now, which ends a hold for an outdated runner once it changes. */
      imageStamp: number;
      freeBytes: number | null;
      freshness: Freshness;
      jobs: Result<CiJob[], GithubFailure>;
      /** GitHub failures in a row before this one. */
      githubFails: number;
    })
  | (Base & { state: 'held'; hold: Hold; imageStamp: number })
  | (Base & { state: 'booting'; boot: Result<number, BootFailure>; runnerFails: number })
  | (Base & { state: 'checking'; check: Result<void, NetworkProblem> })
  | (Base & {
      state: 'running';
      /** False when the registration could not be copied in. */
      started: boolean;
      vmStartedAt: number;
      runnerStartedAt: number;
      exitCode: number | null;
      /** null when GitHub did not answer this time. */
      jobs: CiJob[] | null;
      runnerName: string;
      taken: number | null;
      /** Runner ends without a job in a row before this one. */
      runnerFails: number;
      imageStamp: number;
    });
