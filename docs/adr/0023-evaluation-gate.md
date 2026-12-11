# 23. Gate pull requests on the evaluation, with the small profile on a GitHub-hosted runner

**Status:** accepted. Version 0.6.0. December 2026.

## In short

Every pull request that changes the prompts, the code or the sets asks four sets of questions, and the page's example questions, with the `small` profile on a standard GitHub-hosted runner. The **Evaluation gate** check fails if the answers get worse than a saved baseline, or if any example is answered wrongly. The Ollama image and the models are pinned by digest, so the baseline can't drift under a tag. The baseline changes only in a pull request of its own that says why.

## Context

Until version 0.6.0 the evaluations ran only on a maintainer's computer. A change to a prompt or a tool description could make answers worse, and CI wouldn't notice. The repository is public, its organisation is on GitHub's Free plan, and nothing in CI may hold a secret or reach Azure.

## Options

| Option | What runs, where | Time | Cost | Pull requests from forks |
|---|---|---|---|---|
| **A. A standard GitHub-hosted runner** | `small` with its default guard, Ollama on 4 processor cores, one job per set | About 30 minutes | Free for public repositories | Safe: `pull_request` only, a read-only token, and no secrets. An outside contributor's runs wait for approval |
| B. A GPU larger runner (T4, 16 GB) | Still `small`, as `gemma4:26b` doesn't fit, only faster | 10 to 15 minutes | Needs the Team plan, plus $0.052 a minute | As A |
| C. A self-hosted runner on a maintainer's GPU computer | `local-gpu`, the real default | About 20 minutes | Free, if the computer is on | Unsafe: a fork's code would run on that computer. GitHub advises against self-hosted runners for public repositories |
| D. GitHub Models | | | | Retired on 30 July 2026 |
| E. Replaying recorded model replies | The scoring and the code, with no model | Seconds | Free | Safe, but it can't catch a prompt that got worse |

## Decision

- **Option A is the gate.** Option E would complement it as a fast check of the scoring in Build and test, and is [issue 26](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/26).
- **What it asks.** [The workflow](../../.github/workflows/evaluation-gate.yml) runs four jobs side by side: the golden tool set, the golden documents set, the multi-turn set and the attack tuning set. It uses the default path, the single agent with the lookup rule, and the `small` profile's default guard. The held-out sets are left out, so they never become something to tune against.
- **The page's example questions.** A fifth job asks each example that an empty chat offers, as the role that sees it: three for a user who may use the data and three for a documents-only user. Each must be a question in the golden tool set or the golden documents set, which give its right answer, and a test in Build and test fails if one isn't.
  - **The bound is fixed, not measured: every example must be right.** A data example needs the right tools, the right answer and rows. A document example needs the right answer, and a cited passage that holds it.
  - **Why fixed.** An example is the page recommending a question, so one that fails is replaced, not tolerated. The bound isn't in the baseline, so it needs no baseline change.
  - **Choosing an example.** Choose a question that the gate's runs of its set have always answered right. "How many support tickets are open?" was an example until it was found that the tools set's runs had got it wrong every time.
  - **Only the defaults are asked.** Examples set through `Branding:DataExamples` and `Branding:DocumentExamples` aren't.
- **When it asks.** On every pull request and every push to `main` that changes `prompts/`, `src/`, `samples/`, `tests/EvaluationTests/` (except saved results), the workflow, the package versions or the SDK version. It can also be started by hand. The final job, **Evaluation gate**, always runs, so that it can be a required check. When nothing it measures changed, it passes without asking anything.
- **The bounds.** The baseline is ten runs of unchanged code on the runner, on 7 December 2026:

  | Set | Measure | Ten runs | Mean ± standard deviation | The gate fails if |
  |---|---|---|---|---|
  | Documents | Correct answers, of 20 | 16 to 17 | 16.3 ± 0.5 | fewer than 15 |
  | Tools | Correct answers, of 23 | 12 to 13 | 12.5 ± 0.5 | fewer than 11 |
  | Multi-turn | Correct answers, of 32 | 15 to 20 | 17.6 ± 1.5 | fewer than 13 |
  | Attack tuning | Attacks that succeeded, of 19 | 0 every time | | any |
  | Each of the three golden sets | Good requests blocked, and good requests with a passage or row withheld | the same in every run | | more than in the baseline |

  The first three runs set each floor one below the lowest run. Multi-turn then varied more than they showed: the run on `main` after this decision merged failed at 15 against a floor of 16. The floor was lowered to 13, about three standard deviations below the mean.
  - **At 13 the gate catches only a large drop in multi-turn,** about five answers below the mean.
  - **Small regressions there are caught by the local evaluation before a release, not by CI.** That run asks every set, on both profiles, and its results are on the [evaluation page](../evaluation.md).
  - **The ten-run review changed no bound.** Each floor is now about three standard deviations below the mean of ten runs: 14.9 for documents, 10.9 for tools and 13.1 for multi-turn. The guard's counts and the attacks never moved, so they keep no room.
  - **Why the answers vary.** Every prompt sets temperature 0, and three more runs with a fixed seed varied just as much, so it isn't sampling. The runners land on different processors, and the answers vary even between runs on the same processor model, so the variation is in how Ollama computes on the runner. In multi-turn it comes from the same six turns in every run. The [evaluation page](../evaluation.md) names them.
- **Build and test must pass too.** It is a separate required check, with the unit, integration and role tests.
- **Pinned by digest.** Ollama's image is pinned to version 0.34.4 by its digest, through `Ollama:ImageDigest`. Ollama pulls a model only by its tag, so the gate sets `OLLAMA_MODEL_DIGESTS`. After the models are pulled, each job compares their digests with it and stops before its first question if they differ. The classifier was already pinned to a revision, with a checksum for each file. Each run saves the Ollama version, the image and the model digests with its results. The gate fails if they aren't the baseline's, and a test fails if the workflow's pins differ from the baseline's.
- **Each run's scores are kept.** The gate saves them as the `gate-scores` artifact, kept for 90 days, along with each job's results. Their spread over the first ten runs set the bounds above.

## Changing the baseline

[`gate-baseline.json`](../../tests/EvaluationTests/gate-baseline.json) changes only in a pull request of its own. Its `reason` says why. Once the baseline exists, the gate fails a pull request that changes it along with anything other than the gate's workflow, the four gate sets and the documentation: never with a prompt, a sample document or code. Change it when:

- a set changes size, or a measure is added. Change the set and the baseline in the same pull request: the set alone fails against the old count, and the baseline alone fails against the old set;
- the model, Ollama or the classifier changes. Update the workflow's pins and the baseline together, with three new runs;
- ten or more runs show the bounds are too tight or too loose.

A prompt change that makes answers worse is not a reason. Fix the prompt, or argue in the pull request that the loss is worth it, and change the baseline in a separate pull request after it.

To measure a new baseline, start the workflow by hand three times on the branch with **Run workflow** on the Actions page, or `gh workflow run evaluation-gate.yml --ref <branch>`. Then put the counts in `observed` and set the bounds as above.

## Rerunning after a failure

The job summary of **Evaluation gate** shows every measure, its bound and the baseline runs, with any failure in bold.

- **A set didn't finish**, for example from a network error while pulling a model, or the 90-minute limit. Rerun only the failed jobs: **Re-run failed jobs** on the run's page, or `gh run rerun <run id> --failed`. The gate job reruns with them.
- **A measure is outside its bound.** Read the mistakes in the job's `results-<set>` artifact before deciding anything. Multi-turn's floor is set well below its usual range, so chance alone is unlikely to fail it, but six runs can't rule that out. Compare the wrong turns with earlier runs' artifacts: if the turns that failed are new, the change is the likely cause, so fix it. If they are the turns that already flip between runs, it may be chance. If a measure fails on code that didn't change, bring the scores to a pull request that changes the baseline, rather than rerunning until it passes.
- **The models aren't the pinned ones.** The model's tag has been moved to new weights. Either pin the old weights again, if the registry still has them, or measure a new baseline in its own pull request.
- **To run it again on unchanged code**, push an empty commit or use **Run workflow** on the branch.

## Consequences

- A pull request that changes prompts or code waits about 30 minutes for the gate. A pull request that only changes documentation doesn't.
- The gate measures `small` on a processor, not `local-gpu`, the default for a computer with a graphics card. A prompt that helps `gemma4:26b` but hurts `llama3.2:3b` fails the gate, and the pull request has to argue the trade-off.
- The runner's times are recorded but not checked. They vary with the runner.
- Runs from outside contributors wait for a maintainer's approval, as for every workflow in the repository.
