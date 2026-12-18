// Checks JSON where it enters a part: a schema turns it into its type, or gives a short reason that names the first
// failing path. The reason never holds a value, since values can be private text.
import type { z } from 'zod';

// json: the text is not JSON. schema: it is JSON of the wrong shape.
export type ParseFailure = { ok: false; kind: 'json' | 'schema'; path: string; reason: string };
export type Parsed<T> = { ok: true; value: T } | ParseFailure;

/** The first issue as `<path>: <message>`; the path is `root` for the value itself. */
function failure(error: z.ZodError): ParseFailure {
  const issue = error.issues[0];
  const path = issue && issue.path.length ? issue.path.map(String).join('.') : 'root';
  return { ok: false, kind: 'schema', path, reason: `${path}: ${issue?.message ?? 'invalid'}` };
}

/** Parses a value that is already JSON (a socket message, res.json()). */
export function parseValue<S extends z.ZodType>(schema: S, value: unknown): Parsed<z.infer<S>> {
  const r = schema.safeParse(value);
  return r.success ? { ok: true, value: r.data } : failure(r.error);
}

/** Parses JSON text. */
export function parseJson<S extends z.ZodType>(schema: S, raw: string): Parsed<z.infer<S>> {
  let value: unknown;
  try {
    value = JSON.parse(raw);
  } catch {
    return { ok: false, kind: 'json', path: 'root', reason: 'root: not JSON' };
  }
  return parseValue(schema, value);
}

/** The 400 answer to a request body of the wrong shape. */
export const wrongField = (path: string): string => `Wrong field in the request: ${path}.`;
