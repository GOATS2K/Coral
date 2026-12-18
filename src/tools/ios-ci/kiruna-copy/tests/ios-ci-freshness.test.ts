// The runner's two deadlines: 14 days without a job, and 63 days after a newer release.
import { expect, test } from 'bun:test';
import { DAY } from '../src/ios-ci/config';
import { deadline, freshness, imageRunnerVersion, newer } from '../src/ios-ci/loop/runner-freshness';
import { START } from './fixtures/ios-ci';

const releases = [
  { version: '2.338.0', publishedAt: START - 200 * DAY },
  { version: '2.339.0', publishedAt: START - 100 * DAY },
  { version: '2.341.0', publishedAt: START - 10 * DAY },
  { version: '2.340.0', publishedAt: START - 50 * DAY },
];

test('compares versions as numbers', () => {
  expect(newer('2.340.0', '2.339.0')).toBe(true);
  expect(newer('2.339.10', '2.339.9')).toBe(true);
  expect(newer('2.339.0', '2.339.0')).toBe(false);
});

test('the deadline is 63 days after the oldest newer release', () => {
  expect(deadline('2.339.0', releases)).toBe(START + 13 * DAY);
  expect(deadline('2.341.0', releases)).toBeNull();
});

test('ok, warn 14 days before, then outdated; stale after 14 days without a job', () => {
  const at = (now: number, aliveAt = now) => freshness({ now, aliveAt, imageVersion: '2.339.0', releases }).kind;
  expect(at(START - 2 * DAY)).toBe('ok');
  expect(at(START)).toBe('warn');
  expect(at(START + 13 * DAY)).toBe('outdated');
  expect(freshness({ now: START + 14 * DAY, aliveAt: START, imageVersion: null, releases: null }).kind).toBe('stale');
  expect(freshness({ now: START + 13 * DAY, aliveAt: START, imageVersion: null, releases: null }).kind).toBe('ok');
});

test("reads the runner version from the image script's versions.txt", () => {
  const text = 'image coral-ios-ci built 2026-12-01\nactions runner 2.339.0 (sha256 abc, not registered)\n';
  expect(imageRunnerVersion(text)).toBe('2.339.0');
  expect(imageRunnerVersion('macOS 26.1\n')).toBeNull();
});
