// What ios-ci asks GitHub. Tests use a fake; GithubApi calls the real API with Coral's token.
import type { Result } from '../../shared/result';
import type { CiJob, GithubFailure, RunnerRelease } from './schemas';

export interface CoralGithub {
  /** The jobs of the iOS workflow's queued and running runs. */
  ciJobs(): Promise<Result<CiJob[], GithubFailure>>;
  /** Sets a repository variable of Coral, making it when it is missing. */
  setVariable(name: string, value: string): Promise<Result<void, GithubFailure>>;
  /** The Actions runner's releases, drafts and pre-releases left out. */
  runnerReleases(): Promise<Result<RunnerRelease[], GithubFailure>>;
}
