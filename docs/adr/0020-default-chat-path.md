# 20. Choose the default path by model profile

**Status:** accepted. First decided in version 0.5.0, and changed for `local-gpu` and Foundry in version 0.5.1. December 2026.

## In short

The multi-agent design was built and measured. On this workload, a single agent with a lookup rule matched or beat it, with fewer model calls and in less time, so a single agent with the lookup rule is now the default on every profile. The multi-agent path stays in the code and can still be chosen. Splitting the work between agents is worth it when they need separate permissions, or for long workflows that must be resumed after a failure.

## Context

Three paths answer questions: the single agent (`SingleAgent`), the single agent followed by the verifier (`SingleAgentVerified`), and the multi-agent path (`MultiAgent`). All three have the same conversation memory. The rule for choosing the default is correct answers first, then refusals and unsupported answers caught, then cost.

In version 0.5.0, the multi-agent path answered far more follow-up questions than the single agent: 32 of 32 rather than 20 on `local-gpu`. The single agent's misses were follow-ups where it called no tool. The multi-agent prompts say that earlier answers are not evidence, and the single agent's prompt didn't. So the `local-gpu` default was the multi-agent path, provisionally, until version 0.5.1 could test that rule on the single agent.

Version 0.5.1 tried two changes to the single agent, alone and together. The first is the lookup rule, one sentence added to its prompt: call a tool for every question, including a short follow-up, because earlier answers are not evidence. The second rewrites a follow-up question so that it makes sense on its own. A new held-out multi-turn set of 13 conversations was written and committed before either change was built. The [version 0.5.1 evaluation](../evaluation.md) gives these results on `local-gpu`:

| Path | Single-turn sets (53) | Refusals (10) | Multi-turn, seen (32) | Multi-turn, held out (36) | All sets (126) | Golden set, by median: model calls, tokens, time |
|---|---|---|---|---|---|---|
| Single agent | 51 | 10 | 20 | 23 | 99 | 2, 1,617, 1.6 seconds |
| Single agent with the lookup rule | 53 | 9 | 32 | 36 | 125 | 3, 3,248, 3.1 seconds |
| Single agent with the rewrite | 51 | 10 | 19 | 24 | 99 | 2, 1,618, 1.6 seconds |
| Single agent with both | 53 | 10 | 32 | 36 | 126 | 3, 3,250, 2.6 seconds |
| Single agent, then the verifier | 50 | 10 | 21 | 23 | 99 | 3, 2,344, 2.6 seconds |
| Single agent with the lookup rule, then the verifier | 53 | 8 | 32 | 36 | 124 | 4, 4,023, 4.1 seconds |
| Multi-agent | 50 | 10 | 32 | 34 | 121 | 5, 2,703, 3.9 seconds |

The refusals are the 5 golden questions and the 5 stage 2 document questions that nothing answers. They are counted in the single-turn sets as well, apart from the 5 document questions, which the total adds. The single agent with the lookup rule, then the verifier, was run last, after the held-out set had been read, with no prompts changed.

On `small`, only two paths were run, each taking over an hour on the processor:

| Path | Single-turn sets (53) | Refusals (10) | Multi-turn, seen (32) | Multi-turn, held out (36) | All sets (126) |
|---|---|---|---|---|---|
| Single agent | 40 | 4 | 18 | 21 | 81 |
| Single agent with the lookup rule | 40 | 6 | 20 | 22 | 85 |

## Decision

Each profile in the [AppHost settings](../../src/AppHost/appsettings.json) names its path and whether the single agent has the lookup rule. `Chat:Mode` and `Chat:LookupRule` override them.

| Profile | Default | Why |
|---|---|---|
| `small` (the default profile) | `SingleAgent`, with the lookup rule | It answered 85 of 126 correctly rather than 81, and was no worse on any set, for about a tenth more tokens. The multi-agent path is 3.5 times slower on this profile, and the verifier is not reliable on it. |
| `local-gpu` | `SingleAgent`, with the lookup rule | It ties for the most correct answers and costs the least of the paths that do. See below. |
| Foundry | `SingleAgent`, with the lookup rule | Not measured. Foundry's models are large, so it follows `local-gpu`. |

On `local-gpu`, by the rule:

1. **Correct answers.** The single agent with the lookup rule, with both changes, and with the lookup rule then the verifier all answered every answerable question correctly. The multi-agent path missed 3 single-turn questions and 2 held-out follow-ups.
2. **Refusals and unsupported answers caught.** The single agent with both changes refused all 10, with the lookup rule 9, and with the lookup rule then the verifier 8. Every miss was an empty reply, not an invented answer. The rewrite can't account for the difference, because it doesn't run on a first question, and in a replay the single agent with the lookup rule gave an empty reply to "Who is the chief executive?" 4 times in 10. The verifier caught none of these: an empty answer has no statements, so it passes as checked. It flagged 2 answers that the check counts as correct, and caught no wrong ones, because there were none.
3. **Cost.** The rewrite adds a model call to every follow-up and added nothing on its own, and the verifier adds a model call to every answer. So the single agent with the lookup rule alone is the default.

## Consequences

- **The lookup rule over-fetches.** The single agent now calls a tool for every question, and sometimes one more than it needs, such as a document search for a data question or the same tool twice. On the golden set the right tools were called for 16 of 23 questions rather than 22, and the median question used about twice the tokens of the single agent without the rule, and about a fifth more than the multi-agent path. No answers were lost.
- **The default experience on `local-gpu` is simpler.** It no longer shows the plan, the steps of each agent or the verifier's verdict, and the **Resume** button appears only on the multi-agent path. Set `Chat:Mode` to `MultiAgent` to see them.
- **The multi-agent path stays.** It is built, tested and measured, and its claims stand. Splitting the work is worth it when agents need separate permissions, such as a data agent that alone can reach customer records, or when a long workflow must be resumed from a checkpoint after a failure. This workload has neither: five tools, one small dataset and a few documents, and answers that take seconds.
- **The verifier is not part of any default.** On `local-gpu` it caught 19 of 20 seeded errors, but in version 0.5.1 it didn't make the answers more correct, and it can't catch an empty reply. On `small` it caught 15 of 20, below the 80% bar, and rejected 2 of 10 good answers, so its verdicts there are not reliable.
- **An empty reply is a known fault.** The local model sometimes ends with no text after its last tool call, and the page then shows an empty answer. It is reported as measured.
