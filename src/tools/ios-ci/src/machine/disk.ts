// Free disk where Tart keeps its VMs. A clone needs room for its changes while the job runs.
import { statfs } from 'node:fs/promises';

export interface Disk {
  /** Free bytes on the volume that holds path; null when it can't be read. */
  freeBytes(path: string): Promise<number | null>;
}

export class StatfsDisk implements Disk {
  async freeBytes(path: string): Promise<number | null> {
    try {
      const s = await statfs(path);
      return s.bavail * s.bsize;
    } catch {
      return null;
    }
  }
}
