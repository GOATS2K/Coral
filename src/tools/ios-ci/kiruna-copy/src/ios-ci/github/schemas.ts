// GitHub's answers that ios-ci reads, trimmed to the fields it uses.
import { z } from 'zod';

export const RunsSchema = z.object({
  workflow_runs: z.array(z.object({ id: z.number(), head_repository: z.object({ full_name: z.string() }).nullable() })),
});

export const JobsSchema = z.object({
  jobs: z.array(
    z.object({
      id: z.number(),
      run_id: z.number(),
      status: z.string(),
      labels: z.array(z.string()),
      runner_name: z.string().nullable(),
    }),
  ),
});

export const ReleasesSchema = z.array(
  z.object({ tag_name: z.string(), published_at: z.string().nullable(), draft: z.boolean(), prerelease: z.boolean() }),
);

/** A job of the iOS workflow, with its run's head repository. */
export type CiJob = {
  id: number;
  runId: number;
  /** queued, in_progress, completed, waiting, ... */
  status: string;
  labels: string[];
  runnerName: string | null;
  /** owner/name of the run's head repository; null when GitHub has none (a deleted fork). */
  headRepo: string | null;
};

export type RunnerRelease = { version: string; publishedAt: number };

export type GithubFailure =
  | { kind: 'network' }
  | { kind: 'bad_answer' }
  /** retryAt: when GitHub said to try again (ms), from retry-after or the rate limit's reset. */
  | { kind: 'status'; status: number; retryAt: number | null };
