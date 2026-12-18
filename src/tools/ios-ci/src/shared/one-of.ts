// Whether a value is one of a list, as a type guard. A switch after `if (oneOf(x, LIST)) ...` sees only the other
// members, so the lint still asks for a case when the union gains one.
export function oneOf<T extends string, U extends T>(value: T, list: readonly U[]): value is U {
  return (list as readonly string[]).includes(value);
}
