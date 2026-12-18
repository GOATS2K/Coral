// What the tart CLI prints.
import { z } from 'zod';

/** One row of `tart list --format json`. Other fields are left out. */
export const TartVmSchema = z.object({ Name: z.string(), Source: z.string() });
export const TartListSchema = z.array(TartVmSchema);
export type TartVm = z.infer<typeof TartVmSchema>;
