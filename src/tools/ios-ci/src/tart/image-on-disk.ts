// The image as it is on disk now: a stamp that changes with each rebuild, and the runner version the image script
// wrote. Read each step, so a rebuild is seen while ios-ci runs.
import { existsSync, readFileSync, statSync } from 'node:fs';
import { imageDir, type Paths } from '../config';
import { imageRunnerVersion } from '../loop/runner-freshness';

export type ImageOnDisk = {
  /** The newest change time of versions.txt and the image's folder (ms); 0 when neither is there. */
  stamp: number;
  /** The runner version in ~/.kiruna/ios-ci/versions.txt; null when it is missing or has none. */
  version: string | null;
};

const mtime = (path: string): number => {
  try {
    return statSync(path).mtimeMs;
  } catch {
    return 0;
  }
};

export function readImageOnDisk(paths: Pick<Paths, 'tart' | 'versions'>): ImageOnDisk {
  const version = existsSync(paths.versions) ? imageRunnerVersion(readFileSync(paths.versions, 'utf8')) : null;
  return { stamp: Math.max(mtime(paths.versions), mtime(imageDir(paths))), version };
}
