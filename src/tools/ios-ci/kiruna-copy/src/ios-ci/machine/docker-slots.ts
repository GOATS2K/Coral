// The machine's Docker runs at once, lowered while a VM lives so kiruna's own runs keep their room.
export interface DockerSlots {
  /** Lowers the count by one, never below 1, and keeps the old count. */
  lower(): void;
  /** Gives back a count lowered by this program, unless someone changed it meanwhile. */
  restore(): void;
}
