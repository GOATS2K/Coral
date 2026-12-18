// The report to Coral: on each change and every 5 minutes, and the GitHub API it goes through.
import { describe, expect, test } from 'bun:test';
import { Reporter } from '../src/ios-ci/github/reporter';
import { GithubApi } from '../src/ios-ci/github/github-api';
import { FakeClock, FakeGithub, START, TOKEN } from './fixtures/ios-ci';

describe('Reporter', () => {
  test('sends on change and again after 5 minutes, with the time in seconds', async () => {
    const clock = new FakeClock();
    const gh = new FakeGithub();
    const lines: string[] = [];
    const r = new Reporter({ github: gh, clock, variable: 'SATELLITE_IOS_CI', log: (l) => lines.push(l) });
    await r.report('free');
    await r.report('free');
    clock.t += 4 * 60_000;
    await r.report('free');
    await r.report('busy');
    clock.t += 5 * 60_000;
    await r.report('busy');
    expect(gh.variables).toEqual([`free ${START / 1000}`, `busy ${START / 1000 + 240}`, `busy ${START / 1000 + 540}`]);
    expect(lines).toEqual(['Told Coral: free.', 'Told Coral: busy.']);
  });
});

type Seen = { method: string; url: string; auth: string | null; body: string | null };

function fakeFetch(answers: Array<(s: Seen) => Response>): { fetch: typeof fetch; seen: Seen[] } {
  const seen: Seen[] = [];
  const f = (input: string | URL | Request, init?: RequestInit) => {
    const headers = new Headers(init?.headers);
    const s = {
      method: init?.method ?? 'GET',
      url: input instanceof Request ? input.url : input.toString(),
      auth: headers.get('authorization'),
      body: typeof init?.body === 'string' ? init.body : null,
    };
    seen.push(s);
    const next = answers.shift();
    if (!next) return Promise.reject(new Error('offline'));
    return Promise.resolve(next(s));
  };
  return { fetch: f as typeof fetch, seen };
}

const api = (f: typeof fetch) =>
  new GithubApi({ token: TOKEN, repo: 'GOATS2K/Coral', workflow: 'ios.yml', fetch: f, now: () => START });
const json =
  (v: unknown, status = 200) =>
  () =>
    new Response(JSON.stringify(v), { status });

describe('GithubApi', () => {
  test('sets the variable, and makes it on 404', async () => {
    const { fetch, seen } = fakeFetch([json({ message: 'Not Found' }, 404), () => new Response(null, { status: 201 })]);
    expect((await api(fetch).setVariable('SATELLITE_IOS_CI', 'free 1')).ok).toBe(true);
    expect(seen.map((s) => `${s.method} ${s.url}`)).toEqual([
      'PATCH https://api.github.com/repos/GOATS2K/Coral/actions/variables/SATELLITE_IOS_CI',
      'POST https://api.github.com/repos/GOATS2K/Coral/actions/variables',
    ]);
    expect(seen[1].body).toBe('{"name":"SATELLITE_IOS_CI","value":"free 1"}');
    expect(seen[0].auth).toBe(`Bearer ${TOKEN}`);
  });

  test('reads jobs of queued and running runs with their head repository', async () => {
    const { fetch, seen } = fakeFetch([
      json({ workflow_runs: [{ id: 1, head_repository: { full_name: 'GOATS2K/Coral' } }] }),
      json({
        jobs: [{ id: 10, run_id: 1, status: 'queued', labels: ['coral-ios-vm'], runner_name: null, name: 'ios' }],
      }),
      json({ workflow_runs: [{ id: 2, head_repository: null }] }),
      json({ jobs: [{ id: 20, run_id: 2, status: 'in_progress', labels: [], runner_name: 'satellite' }] }),
    ]);
    const r = await api(fetch).ciJobs();
    expect(r.ok && r.value).toEqual([
      { id: 10, runId: 1, status: 'queued', labels: ['coral-ios-vm'], runnerName: null, headRepo: 'GOATS2K/Coral' },
      { id: 20, runId: 2, status: 'in_progress', labels: [], runnerName: 'satellite', headRepo: null },
    ]);
    expect(seen[0].url).toBe(
      'https://api.github.com/repos/GOATS2K/Coral/actions/workflows/ios.yml/runs?status=queued&per_page=50',
    );
  });

  test('a failure keeps the status and when to try again', async () => {
    const limited = () => new Response('slow down', { status: 429, headers: { 'retry-after': '120' } });
    const reset = () =>
      new Response('', {
        status: 403,
        headers: { 'x-ratelimit-remaining': '0', 'x-ratelimit-reset': String(START / 1000 + 600) },
      });
    const { fetch } = fakeFetch([limited, reset, () => new Response('', { status: 502 }), json({ nope: true })]);
    const a = api(fetch);
    expect(await a.ciJobs()).toEqual({ ok: false, reason: { kind: 'status', status: 429, retryAt: START + 120_000 } });
    expect(await a.ciJobs()).toEqual({ ok: false, reason: { kind: 'status', status: 403, retryAt: START + 600_000 } });
    expect(await a.ciJobs()).toEqual({ ok: false, reason: { kind: 'status', status: 502, retryAt: null } });
    expect(await a.ciJobs()).toEqual({ ok: false, reason: { kind: 'bad_answer' } });
    expect(await a.ciJobs()).toEqual({ ok: false, reason: { kind: 'network' } });
  });

  test('runner releases leave out drafts and pre-releases', async () => {
    const { fetch } = fakeFetch([
      json([
        { tag_name: 'v2.340.0', published_at: '2026-11-01T00:00:00Z', draft: false, prerelease: false },
        { tag_name: 'v2.341.0', published_at: '2026-12-01T00:00:00Z', draft: false, prerelease: true },
        { tag_name: 'v2.342.0', published_at: null, draft: true, prerelease: false },
      ]),
    ]);
    const r = await api(fetch).runnerReleases();
    expect(r.ok && r.value).toEqual([{ version: '2.340.0', publishedAt: Date.parse('2026-11-01T00:00:00Z') }]);
  });
});
