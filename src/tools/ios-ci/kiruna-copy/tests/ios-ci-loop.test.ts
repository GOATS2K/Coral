// The ios-ci loop end to end over fakes: Tart, GitHub, the disk and the clock. machine.yml and state.json are real
// files in a temp folder. No test waits for real time.
import { describe, expect, test } from 'bun:test';
import { existsSync, readdirSync, readFileSync } from 'node:fs';
import { join } from 'node:path';
import { IMAGE, pathsFor } from '../src/ios-ci/config';
import { CREDS, GB, job, LISTENER_SCRIPT, NETWORK_SCRIPT, rig, START, TOKEN } from './fixtures/ios-ci';

const MIN = 60_000;
const docker = (path: string) => /docker: (\d+)/.exec(readFileSync(path, 'utf8'))?.[1];

describe('a job of Coral', () => {
  test('runs in one fresh VM, cut off from the Mac, and the VM is deleted after', async () => {
    const r = rig();
    r.github.jobs = [job()];
    await r.until('booting');
    r.github.jobs = [job({ status: 'in_progress', runnerName: 'satellite' })];
    await r.until('running');
    expect(docker(r.machineYml)).toBe('1');
    expect(readFileSync(r.machineYml, 'utf8')).toContain('# the Mac');
    await r.until('idle');
    await r.loop.step();

    const [name] = r.tart.clones();
    expect(name).toStartWith('kiruna-ios-ci-');
    const byCmd = (cmd: string) => r.tart.calls.filter((c) => c.cmd === cmd);
    expect(byCmd('clone')[0].args).toEqual([IMAGE, name]);
    expect(byCmd('set')[0].args).toEqual([name, '--cpu', '4', '--memory', '8192']);
    expect(byCmd('run')[0].args).toEqual([name, '--no-graphics', '--net-softnet-block=out @host']);
    expect(byCmd('run')[0].args.some((a) => a.startsWith('--dir'))).toBe(false);
    // The network check comes before the registration goes in.
    const order = r.tart.calls.map((c) => (c.args[1] === NETWORK_SCRIPT ? 'check' : c.stdin ? 'copy' : c.cmd));
    expect(order.indexOf('check')).toBeLessThan(order.indexOf('copy'));
    expect(byCmd('start')[0].args[1]).toBe(LISTENER_SCRIPT);
    expect(LISTENER_SCRIPT).toContain('ACTIONS_RUNNER_RETURN_VERSION_DEPRECATED_EXIT_CODE=1');
    expect(byCmd('stop')[0].args[0]).toBe(name);
    expect(byCmd('delete')[0].args[0]).toBe(name);
    expect(r.tart.maxLive).toBe(1);
    expect(docker(r.machineYml)).toBe('2');
    expect(r.github.reported()).toEqual(['busy', 'free']);
    expect(r.lines).toContain('Job 4711 runs on the runner.');
    expect(r.lines).toContain('Runner ended with code 0.');
    expect(r.state.get().lastJobAt).not.toBeNull();
  });

  test('the registration goes in over stdin only, and no secret is in an argv or a log line', async () => {
    const r = rig();
    r.github.jobs = [job()];
    await r.until('running');
    await r.until('idle');
    const copies = r.tart.calls.filter((c) => c.stdin);
    expect(copies.map((c) => c.args[1])).toEqual([
      'mkdir -p ~/actions-runner && umask 077 && cat > ~/actions-runner/.runner',
      'mkdir -p ~/actions-runner && umask 077 && cat > ~/actions-runner/.credentials',
      'mkdir -p ~/actions-runner && umask 077 && cat > ~/actions-runner/.credentials_rsaparams',
    ]);
    expect(new TextDecoder().decode(copies[1].stdin)).toBe(CREDS);
    const visible =
      JSON.stringify(r.tart.calls.map((c) => c.args)) + r.lines.join('\n') + r.github.variables.join('\n');
    for (const secret of [TOKEN, CREDS, 'rsa-SECRET']) expect(visible).not.toContain(secret);
  });

  test("the runner's logs are kept, with names checked", async () => {
    const r = rig();
    r.github.jobs = [job()];
    await r.until('running');
    await r.until('idle');
    const [folder] = readdirSync(pathsFor(r.home).jobs);
    expect(readdirSync(join(pathsFor(r.home).jobs, folder, 'runner')).sort()).toEqual([
      'Runner_20261216.log',
      'Worker_20261216.log',
    ]);
  });
});

describe('which jobs start a VM', () => {
  test("a fork's job starts none", async () => {
    const r = rig();
    r.github.jobs = [job({ headRepo: 'someone/Coral' }), job({ id: 2, headRepo: null })];
    await r.steps(20);
    expect(r.tart.clones()).toEqual([]);
    expect(r.loop.state()).toBe('idle');
  });

  test('no job, no VM, and the Mac reports free', async () => {
    const r = rig();
    r.github.jobs = [job({ labels: ['macos-26'] }), job({ id: 3, status: 'in_progress' })];
    await r.steps(20);
    expect(r.tart.clones()).toEqual([]);
    expect(r.github.reported()).toEqual(['free']);
    expect(r.github.variables.length).toBeGreaterThan(1); // again every 5 minutes
  });
});

describe('the network check', () => {
  for (const [what, out, line] of [
    [
      'the gateway answers',
      'gateway 192.168.64.1\nopen 53\ndns 1.1.1.1 1.0.0.1\n',
      'Network check failed. The Mac answers on port 53.',
    ],
    ['DNS is the Mac', 'gateway 192.168.64.1\ndns 192.168.64.1 \n', 'Network check failed. DNS is 192.168.64.1.'],
  ] as const) {
    test(`${what}: the VM is deleted and no runner starts`, async () => {
      const r = rig();
      r.tart.network = out;
      r.github.jobs = [job()];
      await r.until('held');
      expect(r.tart.calls.some((c) => c.stdin || c.cmd === 'start')).toBe(false);
      expect(r.tart.calls.filter((c) => c.cmd === 'delete')).toHaveLength(1);
      expect(r.lines.filter((l) => l === line)).toHaveLength(1);
      expect(r.github.reported().at(-1)).toBe('busy');
      expect(docker(r.machineYml)).toBe('2');
    });
  }
});

describe('the VM stops early', () => {
  test('after 60 minutes', async () => {
    const r = rig();
    r.tart.listener = null;
    r.github.jobs = [job()];
    await r.until('running');
    r.github.jobs = [job({ status: 'in_progress', runnerName: 'satellite' })];
    await r.until('cleaning');
    expect(r.lines).toContain('The job passed 60 minutes. Stopping the VM.');
    expect(r.clock.now() - START).toBeGreaterThanOrEqual(60 * MIN);
    await r.until('idle');
    expect(r.tart.vms.size).toBe(1);
  });

  test('when no job reaches the runner in 10 minutes', async () => {
    const r = rig();
    r.tart.listener = null;
    r.github.jobs = [job()];
    await r.until('running');
    r.github.jobs = [];
    await r.until('cleaning');
    expect(r.lines).toContain('No job reached the runner in 10 minutes. Stopping the VM.');
    expect(r.clock.now() - START).toBeLessThan(15 * MIN);
  });

  test("at once when the runner took a fork's job", async () => {
    const r = rig();
    r.tart.listener = null;
    r.github.jobs = [job()];
    await r.until('running');
    r.github.jobs = [job({ id: 8, status: 'in_progress', runnerName: 'satellite', headRepo: 'evil/Coral' })];
    await r.until('cleaning');
    expect(r.lines).toContain('Job 8 comes from a fork. Stopping the VM.');
    await r.until('idle');
    expect(r.tart.vms.size).toBe(1);
  });

  test('code 1 after a job ran ends like any other job', async () => {
    const r = rig();
    r.tart.listener = { code: 1, afterMs: 2 * MIN };
    r.github.jobs = [job()];
    await r.until('running');
    r.github.jobs = [job({ status: 'in_progress', runnerName: 'satellite' })];
    await r.until('cleaning');
    await r.loop.step();
    expect(r.loop.state()).toBe('idle');
    expect(r.lines).toContain('Runner ended with code 1.');
  });
});

describe('the runner ends without a job', () => {
  test('a session conflict waits longer each time, and a job resets the waits', async () => {
    const r = rig();
    r.tart.listener = { code: 5, afterMs: MIN };
    r.github.jobs = [job()];
    const waits: number[] = [];
    for (let i = 0; i < 3; i++) {
      await r.until('held');
      const at = r.clock.now();
      await r.until('idle');
      waits.push(Math.round((r.clock.now() - at) / MIN));
    }
    expect(waits).toEqual([1, 2, 4]);
    expect(r.lines).toContain('GitHub has a session for the runner. Trying again in 4 minutes.');
    r.tart.listener = { code: 0, afterMs: MIN };
    await r.until('cleaning');
    await r.until('idle');
    r.tart.listener = { code: 5, afterMs: MIN };
    await r.until('held');
    expect(r.lines).toContain('GitHub has a session for the runner. Trying again in 1 minute.');
  });

  test('code 7 holds until the image is rebuilt, with no new VM meanwhile', async () => {
    const r = rig();
    r.tart.listener = { code: 7, afterMs: MIN };
    r.github.jobs = [job()];
    await r.until('held');
    r.clock.t += 5 * 60 * MIN;
    await r.steps(30);
    expect(r.loop.state()).toBe('held');
    expect(r.tart.clones()).toHaveLength(1);
    r.image = { stamp: 2, version: '2.340.0' };
    r.tart.listener = { code: 0, afterMs: MIN };
    await r.until('booting');
  });

  test('code 7 says rebuild the image, code 1 says register again', async () => {
    for (const [code, line] of [
      [7, 'The runner is too old for GitHub. Rebuild the image. See the README.'],
      [1, 'The runner could not sign in. Register it again. See the README.'],
    ] as const) {
      const r = rig();
      r.tart.listener = { code, afterMs: MIN };
      r.github.jobs = [job()];
      await r.until('held');
      expect(r.lines.filter((l) => l === line)).toHaveLength(1);
      expect(r.github.reported().at(-1)).toBe('busy');
    }
  });
});

describe('the Mac cannot take a job', () => {
  test('under 40 GB free: busy, no VM, and the reason in the log', async () => {
    const r = rig();
    r.disk.free = 32 * GB;
    r.github.jobs = [job()];
    await r.until('held');
    await r.steps(10);
    expect(r.tart.clones()).toEqual([]);
    expect(r.github.reported()).toEqual(['busy']);
    expect(r.lines.filter((l) => l === 'Only 32 GB free. A VM needs 40 GB. Free some disk.')).toHaveLength(1);
    r.disk.free = 80 * GB;
    await r.until('booting');
  });

  test('no job for 14 days: busy, register again', async () => {
    const r = rig();
    r.clock.t = START + 15 * 24 * 60 * MIN;
    await r.until('held');
    expect(r.lines).toContain('No job for 14 days. GitHub may have removed the runner. Register it again.');
  });

  test('63 days after a newer runner: busy, rebuild; 14 days before: a warning', async () => {
    const r = rig();
    const day = 24 * 60 * MIN;
    r.github.releases = [
      { version: '2.339.0', publishedAt: START - 100 * day },
      { version: '2.340.0', publishedAt: START - 55 * day },
    ];
    await r.steps(2);
    expect(r.loop.state()).toBe('idle');
    expect(r.lines.some((l) => l.startsWith('Runner 2.339.0 gets no jobs after'))).toBe(true);
    r.clock.t = START + 9 * day;
    r.restart();
    await r.until('held');
    expect(r.lines).toContain('The runner is too old for GitHub. Rebuild the image. See the README.');
  });

  test('63 days: the hold ends when the image is rebuilt, and a VM reports the version', async () => {
    const r = rig();
    const day = 24 * 60 * MIN;
    r.github.releases = [{ version: '2.340.0', publishedAt: START - 70 * day }];
    await r.until('held');
    r.clock.t += 3 * day;
    await r.steps(20);
    expect(r.loop.state()).toBe('held');
    expect(r.github.reported().at(-1)).toBe('busy');
    r.image = { stamp: 2, version: '2.340.0' };
    r.tart.vmVersions = 'actions runner 2.341.0 (sha256 abc)\n';
    r.github.jobs = [job()];
    await r.until('running');
    expect(r.state.get().image).toEqual({ version: '2.341.0', stamp: 2 });
  });

  test("the VM's version wins over versions.txt for the same image, and a rebuild drops it", async () => {
    const r = rig();
    const day = 24 * 60 * MIN;
    r.github.releases = [{ version: '2.340.0', publishedAt: START - 70 * day }];
    r.image = { stamp: 1, version: null };
    r.state.update({ image: { version: '2.340.0', stamp: 1 } });
    await r.steps(3);
    expect(r.loop.state()).toBe('idle');
    r.image = { stamp: 2, version: '2.339.0' };
    await r.until('held');
    expect(r.lines).toContain('The runner is too old for GitHub. Rebuild the image. See the README.');
  });

  test('an unknown version says so once and turns the 63-day check off', async () => {
    const r = rig();
    const day = 24 * 60 * MIN;
    r.github.releases = [{ version: '2.340.0', publishedAt: START - 70 * day }];
    r.image = { stamp: 0, version: null };
    r.tart.vmVersions = null;
    r.github.jobs = [job()];
    await r.until('running');
    await r.until('idle');
    r.github.jobs = [];
    await r.steps(10);
    expect(r.lines.filter((l) => l === "The image's runner version is unknown. The 63-day check is off.")).toHaveLength(
      1,
    );
    expect(r.github.reported()).toEqual(['busy', 'free']);
    expect(r.state.get().image).toBeNull();
  });

  test('the image is missing', async () => {
    const r = rig();
    r.tart.vms.delete(IMAGE);
    r.github.jobs = [job()];
    await r.until('held');
    expect(
      r.lines.filter((l) => l === 'The image coral-ios-ci is missing. Build it with make-coral-ios-ci.sh.'),
    ).toHaveLength(1);
    expect(r.lines.some((l) => l.startsWith('VM deleted.'))).toBe(false);
    expect(r.tart.calls.some((c) => c.cmd === 'delete' || c.cmd === 'stop')).toBe(false);
    const jobs = pathsFor(r.home).jobs;
    expect(existsSync(jobs) ? readdirSync(jobs) : []).toEqual([]);
    expect(docker(r.machineYml)).toBe('2');
  });

  test('a clone that cannot be set is deleted, with no log folder', async () => {
    const r = rig();
    r.tart.setCode = 1;
    r.github.jobs = [job()];
    await r.until('held');
    expect(r.tart.calls.filter((c) => c.cmd === 'delete')).toHaveLength(1);
    expect(r.tart.calls.some((c) => c.cmd === 'run')).toBe(false);
    expect(r.lines.filter((l) => l.startsWith('Tart could not make the VM.'))).toEqual([
      'Tart could not make the VM. Trying again in 1 minute.',
    ]);
    expect(r.lines.some((l) => l.startsWith('VM deleted.'))).toBe(false);
    const jobs = pathsFor(r.home).jobs;
    expect(existsSync(jobs) ? readdirSync(jobs) : []).toEqual([]);
  });

  test('a failed boot is logged once', async () => {
    const r = rig();
    r.tart.upAfterTries = 1000;
    r.github.jobs = [job()];
    await r.until('held');
    expect(r.lines.filter((l) => l.startsWith('The VM did not start in 3 minutes.'))).toEqual([
      'The VM did not start in 3 minutes. Trying again in 1 minute.',
    ]);
  });
});

describe('GitHub does not answer', () => {
  test('no network, 429 with retry-after, 503: waits and goes on', async () => {
    const r = rig();
    r.github.jobs = { kind: 'network' };
    await r.until('held');
    expect(r.lines).toContain('No network. Trying again in 1 minute.');
    await r.until('idle');
    r.github.jobs = { kind: 'status', status: 429, retryAt: r.clock.now() + 7 * MIN };
    await r.until('held');
    expect(r.lines).toContain('GitHub answered 429. Trying again in 7 minutes.');
    await r.until('idle');
    r.github.jobs = { kind: 'status', status: 503, retryAt: null };
    await r.until('held');
    expect(r.lines).toContain('GitHub answered 503. Trying again in 4 minutes.');
    r.github.jobs = [job()];
    await r.until('booting', 400);
  });

  test('a failed report is tried again', async () => {
    const r = rig();
    r.github.variableFails = { kind: 'status', status: 403, retryAt: null };
    await r.steps(3);
    expect(r.lines.filter((l) => l === 'Could not tell Coral. GitHub answered 403.')).toHaveLength(1);
    r.github.variableFails = null;
    await r.steps(1);
    expect(r.github.reported()).toEqual(['free']);
  });
});

describe('a start after a crash', () => {
  test('deletes only its own old VMs and gives Docker its count back', async () => {
    const r = rig({ yml: 'launchers:\n  docker: 1\n' });
    r.state.update({ lowered: { from: 2, to: 1 } });
    r.tart.vms.set('kiruna-ios-ci-1765880000', 'local');
    r.tart.vms.set('other-vm', 'local');
    r.tart.vms.set('ghcr.io/cirruslabs/macos:latest', 'OCI');
    await r.steps(1);
    expect([...r.tart.vms.keys()].sort()).toEqual(['coral-ios-ci', 'ghcr.io/cirruslabs/macos:latest', 'other-vm']);
    expect(r.lines).toContain('Deleted old VM kiruna-ios-ci-1765880000.');
    expect(docker(r.machineYml)).toBe('2');
    expect(r.state.get().lowered).toBeNull();
  });

  test('keeps a count the user changed meanwhile', async () => {
    const r = rig({ yml: 'launchers:\n  docker: 3\n' });
    r.state.update({ lowered: { from: 2, to: 1 } });
    await r.steps(1);
    expect(docker(r.machineYml)).toBe('3');
    expect(r.state.get().lowered).toBeNull();
  });

  test('a Mac with one Docker run is left as it is', async () => {
    const r = rig({ yml: 'launchers:\n  docker: 1\n' });
    r.github.jobs = [job()];
    await r.until('running');
    expect(docker(r.machineYml)).toBe('1');
    expect(r.state.get().lowered).toBeNull();
  });
});

describe('Ctrl-C', () => {
  test('while a job runs: the VM is deleted, Docker restored, busy reported, the loop ends', async () => {
    const r = rig();
    r.tart.listener = null;
    r.github.jobs = [job()];
    await r.until('running');
    await r.steps(1);
    r.stop.abort();
    await r.until('stopping');
    expect(await r.loop.step()).toBe(false);
    expect(r.tart.vms.size).toBe(1);
    expect(docker(r.machineYml)).toBe('2');
    expect(r.github.reported().at(-1)).toBe('busy');
    expect(r.lines).toContain('Stopped.');
  });
});
