// What ios-ci runs and where it keeps its files. One VM at a time on this Mac, for Coral's iOS workflow only.
import { homedir } from 'node:os';
import { join } from 'node:path';

export const REPO = 'GOATS2K/Coral';
export const WORKFLOW = 'ios.yml';
/** The label the user gave the runner at registration. Jobs carry it in runs-on. */
export const LABEL = 'coral-ios-vm';
export const VARIABLE = 'SATELLITE_IOS_CI';
export const IMAGE = 'coral-ios-ci';
/** Every VM this program makes starts with this; it deletes no other VM. */
export const VM_PREFIX = 'kiruna-ios-ci-';
export const CPU = 4;
export const MEMORY_MB = 8192;

const SECOND = 1000;
const MINUTE = 60 * SECOND;
export const DAY = 24 * 60 * MINUTE;

export const POLL_MS = 30 * SECOND;
export const BOOT_LIMIT_MS = 3 * MINUTE;
export const BOOT_TRY_MS = 3 * SECOND;
export const NO_JOB_MS = 10 * MINUTE;
export const JOB_LIMIT_MS = 60 * MINUTE;
export const REPORT_EVERY_MS = 5 * MINUTE;
export const RELEASES_EVERY_MS = DAY;
export const MIN_FREE_GB = 40;
export const KEEP_JOB_LOGS = 20;
export const STALE_DAYS = 14;
export const OUTDATED_DAYS = 63;
export const WARN_DAYS = 14;

/** Growing waits after the runner ended without a job, in minutes. The last one repeats. */
export const RUNNER_WAITS_MIN = [1, 2, 4, 8, 16, 30];
/** Growing waits while GitHub does not answer, in minutes, when it names no time. */
export const GITHUB_WAITS_MIN = [1, 2, 4, 8, 15];
export const NETWORK_OPEN_WAIT_MS = 30 * MINUTE;
export const REFUSED_WAIT_MS = 60 * MINUTE;
export const IMAGE_MISSING_WAIT_MS = 5 * MINUTE;

/** Must not answer from inside the VM: the gateway is the Mac. DNS, SSH, web and AirPlay. */
export const GATEWAY_PORTS = [22, 53, 80, 443, 5000];
export const DNS_SERVERS = ['1.1.1.1', '1.0.0.1'];

/** The runner's registration files, copied into each VM. */
export const REGISTRATION_FILES = ['.runner', '.credentials', '.credentials_rsaparams'] as const;
export type RegistrationFile = (typeof REGISTRATION_FILES)[number];

export type Paths = {
  dir: string;
  log: string;
  state: string;
  lock: string;
  jobs: string;
  versions: string;
  secrets: string;
  token: string;
  registration: string;
  tart: string;
};

export function pathsFor(home: string = homedir()): Paths {
  const dir = join(home, '.kiruna', 'ios-ci');
  const secrets = join(home, '.kiruna', 'secrets', 'coral-ios-ci');
  return {
    dir,
    log: join(dir, 'ios-ci.log'),
    state: join(dir, 'state.json'),
    lock: join(dir, 'lock'),
    jobs: join(dir, 'jobs'),
    versions: join(dir, 'versions.txt'),
    secrets,
    token: join(secrets, 'github-token'),
    registration: join(secrets, 'runner'),
    tart: process.env.TART_HOME || join(home, '.tart'),
  };
}

/** The image's folder in Tart's home: a rebuild renames a new folder into place. */
export function imageDir(paths: Pick<Paths, 'tart'>): string {
  return join(paths.tart, 'vms', IMAGE);
}
