// The end of a switch over a union: the lint fails when a case is missing, and a value no case took throws.
export function unreachable(x: never): never {
  throw new Error(`unreachable: ${String(x)}`);
}
