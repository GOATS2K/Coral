// machine.yml as the kiruna worker reads it: the Docker count under launchers (or the old runners), every other byte
// kept, and a broken file left alone.
import { describe, expect, test } from 'bun:test';
import { existsSync, mkdtempSync, readFileSync, statSync, writeFileSync } from 'node:fs';
import { homedir, tmpdir } from 'node:os';
import { join } from 'node:path';
import { DEFAULT_DOCKER, machinePath, readDockerSlots, setDockerSlots } from '../src/machine/machine-file';
import { MachineYmlSlots } from '../src/machine/machine-yml-slots';
import { StateFile } from '../src/machine/state-file';

const FULL = `# satellite
name: satellite # the Mac

launchers:
  # Docker runs at once
  docker: 3
  mac: 1

runners:
  docker: 7
paths:
  work: ~/kiruna
`;

function file(text: string): string {
  const path = join(mkdtempSync(join(tmpdir(), 'ios-ci-machine-')), 'machine.yml');
  writeFileSync(path, text);
  return path;
}

describe('readDockerSlots', () => {
  test('reads launchers.docker', () => {
    expect(readDockerSlots(file('launchers:\n  docker: 4\n'))).toBe(4);
  });

  test('reads the old runners.docker when launchers is missing', () => {
    expect(readDockerSlots(file('runners:\n  docker: 5\n'))).toBe(5);
  });

  test('prefers launchers over runners', () => {
    expect(readDockerSlots(file(FULL))).toBe(3);
  });

  test('no launchers block gives the default', () => {
    expect(readDockerSlots(file('name: satellite\n'))).toBe(DEFAULT_DOCKER);
    expect(readDockerSlots(file(''))).toBe(DEFAULT_DOCKER);
  });

  test('docker off, a missing file, invalid YAML or a non-number give null', () => {
    expect(readDockerSlots(file('launchers:\n  docker: off\n'))).toBeNull();
    expect(readDockerSlots('/nonexistent/machine.yml')).toBeNull();
    expect(readDockerSlots(file('launchers: [\n'))).toBeNull();
    expect(readDockerSlots(file('launchers:\n  docker: many\n'))).toBeNull();
    expect(readDockerSlots(file('- a\n- b\n'))).toBeNull();
  });
});

describe('setDockerSlots', () => {
  test('changes only the docker line, and a restore gives back the same bytes', () => {
    const path = file(FULL);
    setDockerSlots(path, 2);
    const lowered = readFileSync(path, 'utf8');
    expect(lowered).toBe(FULL.replace('  docker: 3\n', '  docker: 2\n'));
    expect(readDockerSlots(path)).toBe(2);
    setDockerSlots(path, 3);
    expect(readFileSync(path, 'utf8')).toBe(FULL);
    expect(existsSync(`${path}.tmp`)).toBe(false);
  });

  test('writes the old runners key when the file uses it', () => {
    const path = file('# old\nrunners:\n  docker: 2 # two\n');
    setDockerSlots(path, 1);
    expect(readFileSync(path, 'utf8')).toBe('# old\nrunners:\n  docker: 1 # two\n');
  });

  test('adds the launchers block when the file has none', () => {
    const path = file('# the Mac\nname: satellite\n');
    setDockerSlots(path, 1);
    const text = readFileSync(path, 'utf8');
    expect(text).toStartWith('# the Mac\nname: satellite\n');
    expect(readDockerSlots(path)).toBe(1);
  });

  test('keeps the file mode', () => {
    const path = file('launchers:\n  docker: 2\n');
    Bun.spawnSync(['chmod', '600', path]);
    setDockerSlots(path, 1);
    expect(statSync(path).mode & 0o777).toBe(0o600);
  });

  test('refuses invalid YAML, a non-map file and a missing file, and leaves the file alone', () => {
    for (const text of ['launchers: [\n', '- a\n']) {
      const path = file(text);
      expect(() => setDockerSlots(path, 1)).toThrow();
      expect(readFileSync(path, 'utf8')).toBe(text);
    }
    expect(() => setDockerSlots('/nonexistent/machine.yml', 1)).toThrow();
  });
});

describe('machinePath', () => {
  test('KIRUNA_MACHINE_CONFIG, with ~ expanded, else ~/.kiruna/machine.yml', () => {
    expect(machinePath({})).toBe(join(homedir(), '.kiruna', 'machine.yml'));
    expect(machinePath({ KIRUNA_MACHINE_CONFIG: '/etc/m.yml' })).toBe('/etc/m.yml');
    expect(machinePath({ KIRUNA_MACHINE_CONFIG: '~/m.yml' })).toBe(join(homedir(), 'm.yml'));
  });
});

describe('MachineYmlSlots', () => {
  const slots = (path: string, lines: string[] = []) => {
    const state = new StateFile(join(mkdtempSync(join(tmpdir(), 'ios-ci-state-')), 'state.json'), 0, () => {});
    return { state, slots: new MachineYmlSlots(path, state, (l) => lines.push(l)) };
  };

  test('lowers by one and restores the file byte for byte', () => {
    const path = file(FULL);
    const { slots: s } = slots(path);
    s.lower();
    expect(readDockerSlots(path)).toBe(2);
    s.restore();
    expect(readFileSync(path, 'utf8')).toBe(FULL);
  });

  test('a crash after lowering is restored by the next start', () => {
    const path = file(FULL);
    const first = slots(path);
    first.slots.lower();
    // A new program reads the same state.json.
    const again = new MachineYmlSlots(path, first.state, () => {});
    again.restore();
    expect(readFileSync(path, 'utf8')).toBe(FULL);
    expect(first.state.get().lowered).toBeNull();
  });

  test('never writes a missing file and never goes below 1', () => {
    const missing = join(mkdtempSync(join(tmpdir(), 'ios-ci-none-')), 'machine.yml');
    slots(missing).slots.lower();
    expect(existsSync(missing)).toBe(false);
    const one = file('launchers:\n  docker: 1\n');
    slots(one).slots.lower();
    expect(readFileSync(one, 'utf8')).toBe('launchers:\n  docker: 1\n');
  });

  test('a file it cannot write is left alone and nothing is kept as lowered', () => {
    const path = file('launchers:\n  docker: 2\nbad: [\n');
    const lines: string[] = [];
    const { state, slots: s } = slots(path, lines);
    s.lower();
    expect(state.get().lowered).toBeNull();
    expect(readFileSync(path, 'utf8')).toBe('launchers:\n  docker: 2\nbad: [\n');
  });
});
