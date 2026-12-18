// The image script: valid bash, each "not registered" check on its own line, no kept simulator.
import { expect, setDefaultTimeout, test } from 'bun:test';
import { readFileSync } from 'node:fs';
import { join } from 'node:path';

setDefaultTimeout(30_000);

const path = join(import.meta.dir, '../src/ios-ci/make-coral-ios-ci.sh');
const text = readFileSync(path, 'utf8');

test('is valid bash', () => {
  expect(Bun.spawnSync(['bash', '-n', path]).exitCode).toBe(0);
});

test('has no check in an && list, which set -e would not stop on', () => {
  expect(text).not.toMatch(/\]\s*&&\s*\[/);
  expect(text).toContain('test ! -e .runner\ntest ! -e .credentials\n');
});

test('keeps no simulator', () => {
  expect(text).not.toContain('step simulator');
  expect(text).not.toContain('coral-ci-simulator.txt');
});

test('blocks the Mac and shares no folder', () => {
  expect(text).toContain('--net-softnet-block="out @host"');
  expect(text).not.toContain('--dir');
});
