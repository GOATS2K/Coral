// What ios-ci keeps on disk between starts.
import { z } from 'zod';

export const LoweredSlotsSchema = z.object({ from: z.number().int(), to: z.number().int() });
export type LoweredSlots = z.infer<typeof LoweredSlotsSchema>;

export const CiStateSchema = z.object({
  /** The Docker count before a VM lowered it; given back after the VM or at the next start. */
  lowered: LoweredSlotsSchema.nullable(),
  /** When a job last ran on the runner (ms); null before the first. */
  lastJobAt: z.number().nullable(),
  /** When this file was made (ms). The 14 days count from here before the first job. */
  createdAt: z.number(),
  /** The runner version a VM of the image reported, and the image's stamp then; null before the first VM. */
  image: z.object({ version: z.string(), stamp: z.number() }).nullable(),
});
export type CiState = z.infer<typeof CiStateSchema>;

/** The runner's .runner file: the name GitHub shows on the jobs it runs. */
export const RunnerFileSchema = z.object({ agentName: z.string().min(1) });
