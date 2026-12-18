// The pure parts of ios-ci: decisions, the state table, the listener's exit codes and the network check's output.
import { describe, expect, test } from 'bun:test';
import { POLL_MS } from '../src/ios-ci/config';
import { CI_MOVES, move } from '../src/ios-ci/loop/ci-states';
import { decide, growingWait, networkLine, waitingJob } from '../src/ios-ci/loop/decide';
import { listenerEnd } from '../src/ios-ci/loop/listener-end';
import { CI_STATES, type Facts } from '../src/ios-ci/loop/loop-types';
import { parseNetworkCheck } from '../src/ios-ci/tart/vm-steps';
import { ok } from '../src/shared/result';
import { GB, job, START } from './fixtures/ios-ci';

const MIN = 60_000;
const idle = (over: Partial<Extract<Facts, { state: 'idle' }>> = {}): Facts => ({
  state: 'idle',
  now: START,
  stopAsked: false,
  imageStamp: 1,
  freeBytes: 100 * GB,
  freshness: { kind: 'ok' },
  jobs: ok([]),
  githubFails: 0,
  ...over,
});
const running = (over: Partial<Extract<Facts, { state: 'running' }>> = {}): Facts => ({
  state: 'running',
  now: START + MIN,
  stopAsked: false,
  started: true,
  vmStartedAt: START,
  runnerStartedAt: START,
  exitCode: null,
  jobs: [],
  runnerName: 'satellite',
  taken: null,
  runnerFails: 0,
  imageStamp: 1,
  ...over,
});

describe('state table', () => {
  test('has every state and only moves to known states', () => {
    expect(Object.keys(CI_MOVES).sort()).toEqual([...CI_STATES].sort());
    for (const to of Object.values(CI_MOVES).flat()) expect(CI_STATES).toContain(to);
  });
  test('refuses a move it does not list', () => {
    expect(move('idle', 'booting')).toBe('booting');
    expect(() => move('idle', 'running')).toThrow();
    expect(() => move('running', 'idle')).toThrow();
  });
});

describe('idle', () => {
  test('starts a VM for a queued job of Coral with the label', () => {
    expect(decide(idle({ jobs: ok([job()]) }))).toEqual({ kind: 'start_vm', jobId: 4711 });
  });
  test("leaves out a fork's job, another label and a running job", () => {
    expect(
      waitingJob([job({ headRepo: 'x/Coral' }), job({ labels: ['macos'] }), job({ status: 'in_progress' })]),
    ).toBeUndefined();
    expect(decide(idle({ jobs: ok([job({ headRepo: 'x/Coral' })]) }))).toEqual({ kind: 'wait', ms: POLL_MS });
  });
  test('holds for disk before anything else', () => {
    const d = decide(idle({ freeBytes: 39 * GB, jobs: ok([job()]) }));
    expect(d.kind === 'hold' && d.hold.reason).toBe('disk_low');
  });
  test('stops when asked', () => {
    expect(decide(idle({ stopAsked: true, jobs: ok([job()]) }))).toEqual({ kind: 'stop' });
  });
  test('GitHub waits grow and use the time GitHub names', () => {
    const at = (n: number) => {
      const d = decide(idle({ jobs: { ok: false, reason: { kind: 'network' } }, githubFails: n }));
      return d.kind === 'hold' ? (d.hold.until - START) / MIN : null;
    };
    expect([0, 1, 2, 3, 4, 9].map(at)).toEqual([1, 2, 4, 8, 15, 15]);
    const d = decide(idle({ jobs: { ok: false, reason: { kind: 'status', status: 429, retryAt: START + 3 * MIN } } }));
    expect(d.kind === 'hold' && d.hold.until).toBe(START + 3 * MIN);
  });
});

describe('held', () => {
  const held = (until: number, untilImageChanges: number | null, imageStamp: number): Facts => ({
    state: 'held',
    now: START,
    stopAsked: false,
    hold: { reason: 'runner_outdated', until, line: '', untilImageChanges },
    imageStamp,
  });
  test('a timed hold ends at its time', () => {
    expect(decide(held(START + 10_000, null, 1))).toEqual({ kind: 'wait', ms: 10_000 });
    expect(decide(held(START, null, 1))).toEqual({ kind: 'go_on' });
  });
  test('an outdated runner waits for a new image, however long', () => {
    expect(decide(held(Infinity, 1, 1))).toEqual({ kind: 'wait', ms: POLL_MS });
    expect(decide(held(Infinity, 1, 2))).toEqual({ kind: 'go_on' });
  });
  test('an outdated runner from the release dates holds until the image changes', () => {
    const d = decide(idle({ freshness: { kind: 'outdated', version: '2.339.0' }, imageStamp: 7 }));
    expect(d.kind === 'hold' && d.hold.untilImageChanges).toBe(7);
  });
});

describe('running', () => {
  test('notes the job on our runner once', () => {
    const jobs = [job({ status: 'in_progress', runnerName: 'satellite' })];
    expect(decide(running({ jobs }))).toMatchObject({ kind: 'job_seen', jobId: 4711 });
    expect(decide(running({ jobs, taken: 4711 }))).toEqual({ kind: 'wait', ms: POLL_MS });
  });
  test("another runner's job is not ours", () => {
    expect(decide(running({ jobs: [job({ status: 'in_progress', runnerName: 'GitHub Actions 12' })] }))).toEqual({
      kind: 'wait',
      ms: POLL_MS,
    });
  });
  test('a GitHub failure while running keeps the VM', () => {
    expect(decide(running({ jobs: null }))).toEqual({ kind: 'wait', ms: POLL_MS });
  });
  test('60 minutes is the cap, even with a job', () => {
    expect(decide(running({ now: START + 60 * MIN, taken: 1 }))).toMatchObject({ kind: 'stop_vm', why: 'time_limit' });
  });
  test('the listener ending wins over the limits', () => {
    expect(decide(running({ now: START + 61 * MIN, exitCode: 0 }))).toMatchObject({
      kind: 'clean',
      jobRan: true,
      after: { kind: 'idle' },
    });
  });
});

describe('listener end', () => {
  test('maps the runner exit codes', () => {
    expect(listenerEnd(0, false).kind).toBe('done');
    expect(listenerEnd(5, false).kind).toBe('session_conflict');
    expect(listenerEnd(7, false).kind).toBe('outdated');
    expect(listenerEnd(1, false).kind).toBe('refused');
    expect(listenerEnd(1, true).kind).toBe('done');
    expect(listenerEnd(2, false)).toEqual({ kind: 'failed', code: 2 });
  });
  test('growing waits stop at the last', () => {
    expect([0, 1, 5, 9].map((n) => growingWait([1, 2, 4, 8, 16, 30], n) / MIN)).toEqual([1, 2, 30, 30]);
  });
});

describe('network check', () => {
  test('passes with no open port and the two DNS servers', () => {
    expect(parseNetworkCheck(0, 'gateway 192.168.64.1\ndns 1.1.1.1 1.0.0.1 \n').ok).toBe(true);
  });
  test('fails on ping, a port, other DNS, no gateway or no answer', () => {
    const why = (code: number, out: string) => {
      const r = parseNetworkCheck(code, out);
      return r.ok ? null : r.reason;
    };
    expect(why(0, 'gateway 10.0.0.1\nopen ping\ndns 1.1.1.1 1.0.0.1')).toEqual({ kind: 'gateway', port: 'ping' });
    expect(why(0, 'gateway 10.0.0.1\nopen 22\ndns 1.1.1.1 1.0.0.1')).toEqual({ kind: 'gateway', port: 22 });
    expect(why(0, 'gateway 10.0.0.1\ndns 1.0.0.1 1.1.1.1')).toEqual({ kind: 'dns', servers: ['1.0.0.1', '1.1.1.1'] });
    expect(why(0, 'gateway 10.0.0.1\ndns 1.1.1.1 1.0.0.1 8.8.8.8')).toEqual({
      kind: 'dns',
      servers: ['1.1.1.1', '1.0.0.1', '8.8.8.8'],
    });
    expect(why(0, 'gateway \n')).toEqual({ kind: 'no_gateway' });
    expect(why(0, "gateway 10.0.0.1\ndns There aren't any DNS Servers set on Ethernet.")).toEqual({
      kind: 'dns',
      servers: [],
    });
    expect(networkLine({ kind: 'dns', servers: [] })).toBe('Network check failed. The VM has no DNS servers.');
    expect(why(1, '')).toEqual({ kind: 'no_answer' });
    expect(why(0, 'gateway 10.0.0.1\n')).toEqual({ kind: 'no_answer' });
  });
});
