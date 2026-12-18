// The loop's one table of states and the moves each may make. move() is the only way to change state.
import type { CiStateName } from './loop-types';

export const CI_MOVES: Record<CiStateName, readonly CiStateName[]> = {
  starting: ['idle', 'held', 'stopping'],
  idle: ['booting', 'held', 'stopping'],
  held: ['idle', 'stopping'],
  booting: ['checking', 'cleaning'],
  checking: ['running', 'cleaning'],
  running: ['cleaning'],
  cleaning: ['idle', 'held', 'stopping'],
  stopping: [],
};

/** The new state; throws for a move the table does not have, which is a bug. */
export function move(from: CiStateName, to: CiStateName): CiStateName {
  if (!CI_MOVES[from].includes(to)) throw new Error(`ios-ci: no move from ${from} to ${to}`);
  return to;
}
