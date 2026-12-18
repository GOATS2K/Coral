// ios-ci: runs Coral's iOS CI jobs in a fresh Tart VM on this Mac, one at a time. Started by hand with
// `bun run ios-ci`; Ctrl-C stops it. See README.md.
import {
  appendFileSync,
  existsSync,
  mkdirSync,
  readFileSync,
  renameSync,
  rmSync,
  statSync,
  writeFileSync,
} from 'node:fs';
import { machinePath } from '../worker/machine/machine-config';
import { KEEP_JOB_LOGS, pathsFor, REPO, VARIABLE, WORKFLOW, type Paths } from './config';
import { GithubApi } from './github/github-api';
import { Reporter } from './github/reporter';
import { CiLoop } from './loop/ci-loop';
import { SystemClock } from './machine/clock';
import { StatfsDisk } from './machine/disk';
import { JobLogs } from './machine/job-logs';
import { MachineYmlSlots } from './machine/machine-yml-slots';
import { readSecrets, secretProblemLine } from './machine/secrets';
import { StateFile } from './machine/state-file';
import { readImageOnDisk } from './tart/image-on-disk';
import { TartCli } from './tart/tart-cli';
import { VmSteps } from './tart/vm-steps';

const MAX_LOG_BYTES = 5 * 1024 * 1024;

function logTo(path: string): (line: string) => void {
  return (line) => {
    const stamped = `${new Date().toISOString()} ${line}`;
    console.info(stamped);
    try {
      if (existsSync(path) && statSync(path).size > MAX_LOG_BYTES) renameSync(path, `${path}.old`);
      appendFileSync(path, `${stamped}\n`);
    } catch {
      // The line is on stdout; a full disk must not stop the loop.
    }
  };
}

const alive = (pid: number): boolean => {
  try {
    process.kill(pid, 0);
    return true;
  } catch {
    return false;
  }
};

/** One copy at a time: two would each start VMs and each lower Docker. */
function takeLock(path: string, log: (line: string) => void): boolean {
  const pid = existsSync(path) ? Number(readFileSync(path, 'utf8').trim()) : 0;
  if (pid && pid !== process.pid && alive(pid)) {
    log(`ios-ci runs already (pid ${pid}).`);
    return false;
  }
  writeFileSync(path, String(process.pid));
  return true;
}

function build(paths: Paths, log: (line: string) => void, signal: AbortSignal): CiLoop | null {
  const secrets = readSecrets(paths);
  if (!secrets.ok) {
    log(secretProblemLine(secrets.reason));
    return null;
  }
  const clock = new SystemClock();
  const state = new StateFile(paths.state, clock.now(), log);
  const github = new GithubApi({ token: secrets.value.token, repo: REPO, workflow: WORKFLOW });
  return new CiLoop({
    vm: new VmSteps(new TartCli(log), clock),
    github,
    reporter: new Reporter({ github, clock, variable: VARIABLE, log }),
    slots: new MachineYmlSlots(machinePath(), state, log),
    disk: new StatfsDisk(),
    clock,
    state,
    logs: new JobLogs(paths.jobs, KEEP_JOB_LOGS),
    secrets: secrets.value,
    paths,
    image: () => readImageOnDisk(paths),
    log,
    signal,
  });
}

async function main(): Promise<number> {
  const paths = pathsFor();
  mkdirSync(paths.dir, { recursive: true, mode: 0o700 });
  const log = logTo(paths.log);
  if (!takeLock(paths.lock, log)) return 1;
  const stop = new AbortController();
  const onSignal = () => {
    if (stop.signal.aborted) return;
    log('Stopping.');
    stop.abort();
  };
  process.on('SIGINT', onSignal);
  process.on('SIGTERM', onSignal);
  try {
    while (!stop.signal.aborted) {
      const loop = build(paths, log, stop.signal);
      if (!loop) return 1;
      try {
        await loop.run();
      } catch (err) {
        // A new loop starts by deleting its old VMs and giving Docker its count back.
        log(`ios-ci failed: ${err instanceof Error ? err.message : String(err)}. Starting again in 1 minute.`);
        await new SystemClock().sleep(60_000, stop.signal);
      }
    }
    return 0;
  } finally {
    rmSync(paths.lock, { force: true });
  }
}

process.exit(await main());
