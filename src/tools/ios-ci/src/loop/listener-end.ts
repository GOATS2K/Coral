// The Actions runner's listener exit code as a typed end. The codes are the runner's own constants (ReturnCode in
// its source), so no log text is read.
export type ListenerEnd =
  | { kind: 'done' }
  | { kind: 'session_conflict' }
  | { kind: 'refused' }
  | { kind: 'outdated' }
  | { kind: 'failed'; code: number };

export function listenerEnd(code: number, jobSeen: boolean): ListenerEnd {
  if (code === 0) return { kind: 'done' };
  if (code === 5) return { kind: 'session_conflict' };
  if (code === 7) return { kind: 'outdated' };
  // 1 is a terminated error: before a job it means the runner could not sign in, for example a deleted registration.
  if (code === 1) return jobSeen ? { kind: 'done' } : { kind: 'refused' };
  return { kind: 'failed', code };
}
