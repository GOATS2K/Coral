// TartCli against a stand-in tart script: the argv it passes, stdin for secrets, exit codes and the list's schema.
import { afterAll, expect, setDefaultTimeout, test } from 'bun:test';
import { chmodSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { TartCli } from '../src/ios-ci/tart/tart-cli';

setDefaultTimeout(30_000);

const dir = mkdtempSync(join(tmpdir(), 'ios-ci-tart-'));
const record = join(dir, 'calls');
const bin = join(dir, 'tart');
writeFileSync(
  bin,
  `#!/usr/bin/env bash
printf '%s|' "$@" >> ${record}; echo >> ${record}
case "$1" in
  list) echo '[{"Name":"coral-ios-ci","Source":"local","State":"stopped"},{"Name":"kiruna-ios-ci-1","Source":"local"}]' ;;
  exec) if [ "$2" = "-i" ]; then cat > ${join(dir, 'stdin')}; fi; echo out; exit 3 ;;
  run) echo booted; exit 0 ;;
esac
`,
);
chmodSync(bin, 0o755);
afterAll(() => rmSync(dir, { recursive: true, force: true }));

test('passes fixed argv, secrets over stdin, and keeps exit codes', async () => {
  const lines: string[] = [];
  const tart = new TartCli((l) => lines.push(l), bin);
  expect(await tart.list()).toEqual([
    { Name: 'coral-ios-ci', Source: 'local' },
    { Name: 'kiruna-ios-ci-1', Source: 'local' },
  ]);
  expect(
    await tart.exec('vm1', 'cat > ~/actions-runner/.credentials', { stdin: new TextEncoder().encode('SECRET') }),
  ).toEqual({ code: 3, stdout: 'out\n' });
  const run = tart.run('vm1', join(dir, 'vm.log'));
  expect(await run.done).toBe(0);
  expect(run.code()).toBe(0);
  expect(readFileSync(join(dir, 'vm.log'), 'utf8')).toBe('booted\n');
  await tart.set('vm1', 4, 8192);
  expect(readFileSync(join(dir, 'stdin'), 'utf8')).toBe('SECRET');
  const calls = readFileSync(record, 'utf8').trim().split('\n');
  expect(calls).toEqual([
    'list|--format|json|',
    'exec|-i|vm1|bash|-c|cat > ~/actions-runner/.credentials|',
    'run|vm1|--no-graphics|--net-softnet-block=out @host|',
    'set|vm1|--cpu|4|--memory|8192|',
  ]);
  expect(calls.join('\n')).not.toContain('SECRET');
  expect(lines).toEqual([]);
});
