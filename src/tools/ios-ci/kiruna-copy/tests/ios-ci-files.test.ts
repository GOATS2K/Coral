// ios-ci's own files: secrets, job log folders, state.json and machine.yml's Docker count.
import { describe, expect, test } from 'bun:test';
import { chmodSync, mkdirSync, mkdtempSync, readdirSync, readFileSync, utimesSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { imageDir, pathsFor } from '../src/ios-ci/config';
import { readImageOnDisk } from '../src/ios-ci/tart/image-on-disk';
import { folderName, JobLogs } from '../src/ios-ci/machine/job-logs';
import { MachineYmlSlots } from '../src/ios-ci/machine/machine-yml-slots';
import { readSecrets, secretProblemLine } from '../src/ios-ci/machine/secrets';
import { StateFile } from '../src/ios-ci/machine/state-file';
import { START } from './fixtures/ios-ci';

const tmp = () => mkdtempSync(join(tmpdir(), 'ios-ci-files-'));

function writeSecrets(home: string, mode = 0o600) {
  const p = pathsFor(home);
  mkdirSync(p.registration, { recursive: true });
  const files: Record<string, string> = {
    [p.token]: 'github_pat_x\n',
    [join(p.registration, '.runner')]: '﻿{"agentId":3,"agentName":"satellite","poolId":1}',
    [join(p.registration, '.credentials')]: '{"scheme":"OAuth"}',
    [join(p.registration, '.credentials_rsaparams')]: '{"d":"x"}',
  };
  for (const [path, text] of Object.entries(files)) {
    writeFileSync(path, text);
    chmodSync(path, mode);
  }
  return p;
}

describe('secrets', () => {
  test('reads the token, the runner name and the three files', () => {
    const r = readSecrets(writeSecrets(tmp()));
    if (!r.ok) throw new Error('not read');
    expect(r.value.token).toBe('github_pat_x');
    expect(r.value.runnerName).toBe('satellite');
    expect(Object.keys(r.value.registration).sort()).toEqual(['.credentials', '.credentials_rsaparams', '.runner']);
  });

  test('refuses files others can read, and names a missing one', () => {
    const open = readSecrets(writeSecrets(tmp(), 0o644));
    expect(open.ok ? null : secretProblemLine(open.reason)).toMatch(
      /^Others can read .*github-token\. Run chmod 600 on it\.$/,
    );
    const missing = readSecrets(pathsFor(tmp()));
    expect(missing.ok ? null : secretProblemLine(missing.reason)).toMatch(
      /^Missing .*coral-ios-ci\/github-token\. See the README\.$/,
    );
  });
});

describe('job logs', () => {
  test('21 jobs leave the 20 newest folders', () => {
    const root = tmp();
    const logs = new JobLogs(root, 20);
    for (let i = 0; i < 21; i++) logs.open(START + i * 3_600_000);
    const left = readdirSync(root).sort();
    expect(left).toHaveLength(20);
    expect(left).not.toContain(folderName(START));
    expect(left).toContain(folderName(START + 20 * 3_600_000));
    expect(logs.open(START + 21 * 3_600_000)).toStartWith(root);
    expect(readdirSync(root)).toHaveLength(20);
  });
});

describe('state file', () => {
  test('keeps its values across a restart and starts fresh from a bad file', () => {
    const path = join(tmp(), 'state.json');
    const a = new StateFile(path, START, () => {});
    a.update({ lastJobAt: START + 5, lowered: { from: 2, to: 1 } });
    expect(new StateFile(path, START + 99, () => {}).get()).toEqual({
      lastJobAt: START + 5,
      lowered: { from: 2, to: 1 },
      createdAt: START,
      image: null,
    });
    writeFileSync(path, '{"lowered": "x"}');
    const lines: string[] = [];
    expect(new StateFile(path, START + 99, (l) => lines.push(l)).get().createdAt).toBe(START + 99);
    expect(lines).toHaveLength(1);
  });
});

describe('image on disk', () => {
  test("reads versions.txt's runner version, and the stamp moves with a rebuild", () => {
    const paths = pathsFor(tmp());
    expect(readImageOnDisk(paths)).toEqual({ stamp: 0, version: null });
    mkdirSync(paths.dir, { recursive: true });
    writeFileSync(paths.versions, 'actions runner 2.340.0 (sha256 abc)\n');
    const first = readImageOnDisk(paths);
    expect(first.version).toBe('2.340.0');
    mkdirSync(imageDir(paths), { recursive: true });
    utimesSync(imageDir(paths), new Date(first.stamp + 60_000), new Date(first.stamp + 60_000));
    expect(readImageOnDisk(paths).stamp).toBeGreaterThan(first.stamp + 59_000);
  });
});

describe('Docker count in machine.yml', () => {
  test('lowers by one and gives it back, comments kept', () => {
    const dir = tmp();
    const yml = join(dir, 'machine.yml');
    writeFileSync(yml, '# satellite\nlaunchers:\n  docker: 2 # two boxes\n  host: 1\nlabels:\n  - studio\n');
    const state = new StateFile(join(dir, 'state.json'), START, () => {});
    const slots = new MachineYmlSlots(yml, state, () => {});
    slots.lower();
    expect(readFileSync(yml, 'utf8')).toContain('docker: 1');
    expect(state.get().lowered).toEqual({ from: 2, to: 1 });
    slots.lower(); // a second lower while lowered does nothing
    expect(readFileSync(yml, 'utf8')).toContain('docker: 1');
    slots.restore();
    expect(readFileSync(yml, 'utf8')).toBe(
      '# satellite\nlaunchers:\n  docker: 2 # two boxes\n  host: 1\nlabels:\n  - studio\n',
    );
    expect(state.get().lowered).toBeNull();
  });

  test('writes no machine.yml when there is none', () => {
    const dir = tmp();
    const state = new StateFile(join(dir, 'state.json'), START, () => {});
    new MachineYmlSlots(join(dir, 'machine.yml'), state, () => {}).lower();
    expect(readdirSync(dir)).toEqual([]);
  });
});
