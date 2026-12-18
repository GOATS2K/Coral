// CoralGithub over GitHub's REST API. The token goes only into the Authorization header. A failure keeps the status
// and when to try again, never the answer's text.
import type { z } from 'zod';
import { parseValue } from '../../shared/parse';
import { fail, ok, type Result } from '../../shared/result';
import type { CoralGithub } from './coral-github';
import { JobsSchema, ReleasesSchema, RunsSchema, type CiJob, type GithubFailure, type RunnerRelease } from './schemas';

export type GithubApiOptions = {
  token: string;
  repo: string;
  workflow: string;
  fetch?: typeof fetch;
  now?: () => number;
};

const API = 'https://api.github.com';

export class GithubApi implements CoralGithub {
  private readonly fetch: typeof fetch;
  private readonly now: () => number;

  constructor(private readonly opts: GithubApiOptions) {
    this.fetch = opts.fetch ?? fetch;
    this.now = opts.now ?? Date.now;
  }

  private async call(
    method: string,
    path: string,
    body?: unknown,
  ): Promise<Result<{ status: number; json: unknown }, GithubFailure>> {
    let res: Response;
    try {
      res = await this.fetch(`${API}${path}`, {
        method,
        headers: {
          authorization: `Bearer ${this.opts.token}`,
          accept: 'application/vnd.github+json',
          'x-github-api-version': '2022-11-28',
          'user-agent': 'kiruna-ios-ci',
          ...(body === undefined ? {} : { 'content-type': 'application/json' }),
        },
        body: body === undefined ? undefined : JSON.stringify(body),
        signal: AbortSignal.timeout(30_000),
      });
    } catch {
      return fail({ kind: 'network' });
    }
    if (res.status === 404 || res.ok) {
      const text = await res.text().catch(() => '');
      let json: unknown = null;
      try {
        json = text ? JSON.parse(text) : null;
      } catch {
        if (res.ok) return fail({ kind: 'bad_answer' });
      }
      return ok({ status: res.status, json });
    }
    return fail({ kind: 'status', status: res.status, retryAt: this.retryAt(res.headers) });
  }

  /** retry-after (seconds), else the rate limit's reset when none are left. */
  private retryAt(h: Headers): number | null {
    const after = Number(h.get('retry-after'));
    if (h.get('retry-after') && Number.isFinite(after)) return this.now() + after * 1000;
    const reset = Number(h.get('x-ratelimit-reset'));
    if (h.get('x-ratelimit-remaining') === '0' && Number.isFinite(reset) && reset > 0) return reset * 1000;
    return null;
  }

  private async get<S extends z.ZodType>(path: string, schema: S): Promise<Result<z.infer<S>, GithubFailure>> {
    const r = await this.call('GET', path);
    if (!r.ok) return r;
    if (r.value.status === 404) return fail({ kind: 'status', status: 404, retryAt: null });
    const parsed = parseValue(schema, r.value.json);
    // The caller's line says so: "GitHub sent an answer it could not read."
    return parsed.ok ? ok(parsed.value) : fail({ kind: 'bad_answer' });
  }

  async ciJobs(): Promise<Result<CiJob[], GithubFailure>> {
    const out: CiJob[] = [];
    for (const status of ['queued', 'in_progress']) {
      const runs = await this.get(
        `/repos/${this.opts.repo}/actions/workflows/${this.opts.workflow}/runs?status=${status}&per_page=50`,
        RunsSchema,
      );
      if (!runs.ok) return runs;
      for (const run of runs.value.workflow_runs) {
        const jobs = await this.get(`/repos/${this.opts.repo}/actions/runs/${run.id}/jobs?per_page=100`, JobsSchema);
        if (!jobs.ok) return jobs;
        for (const j of jobs.value.jobs) {
          out.push({
            id: j.id,
            runId: j.run_id,
            status: j.status,
            labels: j.labels,
            runnerName: j.runner_name,
            headRepo: run.head_repository?.full_name ?? null,
          });
        }
      }
    }
    return ok(out);
  }

  async setVariable(name: string, value: string): Promise<Result<void, GithubFailure>> {
    const patched = await this.call('PATCH', `/repos/${this.opts.repo}/actions/variables/${name}`, { name, value });
    if (!patched.ok) return patched;
    if (patched.value.status !== 404) return ok(undefined);
    const made = await this.call('POST', `/repos/${this.opts.repo}/actions/variables`, { name, value });
    if (!made.ok) return made;
    return made.value.status === 404 ? fail({ kind: 'status', status: 404, retryAt: null }) : ok(undefined);
  }

  async runnerReleases(): Promise<Result<RunnerRelease[], GithubFailure>> {
    const r = await this.get('/repos/actions/runner/releases?per_page=50', ReleasesSchema);
    if (!r.ok) return r;
    return ok(
      r.value
        .filter((x) => !x.draft && !x.prerelease && x.published_at)
        .map((x) => ({ version: x.tag_name.replace(/^v/, ''), publishedAt: Date.parse(x.published_at ?? '') })),
    );
  }
}
