// Tells Coral whether this Mac can take a job: the repository variable holds "free <unix seconds>" or "busy <unix
// seconds>". Sent on each change and every 5 minutes, so a Mac that sleeps or stops leaves an old time behind.
import { REPORT_EVERY_MS } from '../config';
import type { Clock } from '../machine/clock';
import type { CoralGithub } from './coral-github';
import type { GithubFailure } from './schemas';

export type Availability = 'free' | 'busy';

export function failureText(f: GithubFailure): string {
  if (f.kind === 'network') return 'No network.';
  if (f.kind === 'bad_answer') return 'GitHub sent an answer it could not read.';
  if (f.status === 401) return 'GitHub refused the token. Make a new one. See the README.';
  return `GitHub answered ${f.status}.`;
}

export type ReporterOptions = {
  github: CoralGithub;
  clock: Clock;
  /** The repository variable that holds the report. */
  variable: string;
  log: (line: string) => void;
};

export class Reporter {
  private sent: Availability | null = null;
  private sentAt = 0;
  private failing = false;

  constructor(private readonly opts: ReporterOptions) {}

  async report(state: Availability): Promise<void> {
    const now = this.opts.clock.now();
    if (state === this.sent && now - this.sentAt < REPORT_EVERY_MS) return;
    const r = await this.opts.github.setVariable(this.opts.variable, `${state} ${Math.floor(now / 1000)}`);
    if (!r.ok) {
      if (!this.failing) this.opts.log(`Could not tell Coral. ${failureText(r.reason)}`);
      this.failing = true;
      this.sent = null;
      return;
    }
    this.failing = false;
    if (state !== this.sent) this.opts.log(`Told Coral: ${state}.`);
    this.sent = state;
    this.sentAt = now;
  }
}
