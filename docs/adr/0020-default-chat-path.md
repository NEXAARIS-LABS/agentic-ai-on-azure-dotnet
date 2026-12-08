# 20. Choose the default path by model profile

**Status:** accepted. First decided in version 0.5.0, changed for `local-gpu` and Foundry in version 0.5.1, and confirmed on the harder set in version 0.6.0. December 2026.

## In short

The multi-agent design was built and measured. On the version 0.5.1 sets, a single agent with a lookup rule matched or beat it, with fewer model calls and in less time. On the harder set in version 0.6.0 it was more accurate, 58 of 63 against 53, with fewer model calls, 3 against 5 at the median, but slower, 5.5 seconds against 4.7 at the median, and it used more tokens, 3,707 against 3,210. So a single agent with the lookup rule is the default on every profile. The multi-agent path stays in the code and can still be chosen. Splitting the work between agents is worth it when they need separate permissions, or for long workflows that must be resumed after a failure.

## Context

Three paths answer questions: the single agent (`SingleAgent`), the single agent followed by the verifier (`SingleAgentVerified`), and the multi-agent path (`MultiAgent`). All three have the same conversation memory. The rule for choosing the default is correct answers first, then refusals and unsupported answers caught, then cost.

In version 0.5.0, the multi-agent path answered far more follow-up questions than the single agent: 32 of 32 rather than 20 on `local-gpu`. The single agent's misses were follow-ups where it called no tool. The multi-agent prompts say that earlier answers are not evidence, and the single agent's prompt didn't. So the `local-gpu` default was the multi-agent path, provisionally, until version 0.5.1 could test that rule on the single agent.

Version 0.5.1 tried two changes to the single agent, alone and together. The first is the lookup rule, one sentence added to its prompt: call a tool for every question, including a short follow-up, because earlier answers are not evidence. The second rewrites a follow-up question so that it makes sense on its own. A new held-out multi-turn set of 13 conversations was written and committed before either change was built.

During the evaluation, a replay of "Who is the chief executive?" showed that the single agent sometimes gave an empty reply. At the tool-round limit the tools are taken away, but the local model asked for one more search anyway, so its reply had no text, and the verifier passed it because it had no statements to check. That was fixed in code, with no prompt changed: one final call answers from the evidence with the multi-agent answer prompt and no tools, and if that is empty too, the page shows the refusal with a notice and the verifier reports it as not checked. All seven paths were then run again on `local-gpu` with the same code, after the held-out set had been read. The [evaluation](../evaluation.md) shows the runs before and after the fix side by side. These are the runs after it:

| Path | Single-turn sets (53) | Refusals (10) | Multi-turn, seen (32) | Multi-turn, held out (36) | All sets (126) | Fallback fired | Golden set, by median: model calls, tokens, time |
|---|---|---|---|---|---|---|---|
| Single agent | 51 | 10 | 21 | 24 | 101 | 0 | 2, 1,616, 1.5 seconds |
| Single agent with the lookup rule | 53 | 10 | 32 | 36 | 126 | 2 | 3, 3,254, 2.5 seconds |
| Single agent with the rewrite | 51 | 10 | 19 | 24 | 99 | 1 | 2, 1,616, 1.5 seconds |
| Single agent with both | 53 | 10 | 32 | 36 | 126 | 2 | 3, 3,251, 2.5 seconds |
| Single agent, then the verifier | 49 | 10 | 20 | 22 | 96 | 1 | 3, 2,343, 2.7 seconds |
| Single agent with the lookup rule, then the verifier | 53 | 10 | 32 | 36 | 126 | 1 | 4, 4,019, 3.9 seconds |
| Multi-agent | 50 | 10 | 32 | 34 | 121 | No fallback | 5, 2,703, 3.6 seconds |

The refusals are the 5 golden questions and the 5 stage 2 document questions that nothing answers. They are counted in the single-turn sets as well, apart from the 5 document questions, which the total adds. No path gave an empty reply after the fix. The fallback uses the multi-agent answer prompt, which says not to treat earlier answers as evidence, but it never fired on the single agent without the lookup rule, so that baseline didn't get the rule's wording.

On `small`, only two paths were run, each taking over an hour on the processor, both with the same code after the fix:

| Path | Single-turn sets (53) | Refusals (10) | Multi-turn, seen (32) | Multi-turn, held out (36) | All sets (126) |
|---|---|---|---|---|---|
| Single agent | 40 | 3 | 18 | 22 | 81 |
| Single agent with the lookup rule | 40 | 6 | 17 | 22 | 82 |

Before the fix they answered 81 and 85. After it the rule still refuses more of the questions that nothing answers, but on this profile it no longer helps with follow-ups: the same 13 of 23 held-out follow-ups, and 8 of 20 seen follow-ups rather than 10. Neither gave an empty reply. The two runs used different versions of the runner script: the lookup-rule run's adds a start-up watchdog for issue 12, drops the hang-dump options and stops a run by process id, none of which touches the app. Both shared the machine with other work, so their times aren't comparable.

## Decision

Each profile in the [AppHost settings](../../src/AppHost/appsettings.json) names its path and whether the single agent has the lookup rule. `Chat:Mode` and `Chat:LookupRule` override them.

| Profile | Default | Why |
|---|---|---|
| `small` (the default profile) | `SingleAgent`, with the lookup rule | It answered 82 of 126 correctly rather than 81 after the fix, refusing 6 of the 10 questions that nothing answers rather than 3, though it answered 8 of the 20 seen follow-ups rather than 10, for about a tenth more tokens. The margin is small. It keeps one default on every profile. The multi-agent path is 3.5 times slower on this profile, and the verifier is not reliable on it. |
| `local-gpu` | `SingleAgent`, with the lookup rule | It ties for the most correct answers and costs the least of the paths that do. See below. |
| Foundry | `SingleAgent`, with the lookup rule | Not measured. Foundry's models are large, so it follows `local-gpu`. |

On `local-gpu`, by the rule:

1. **Correct answers.** The single agent with the lookup rule, with both changes, and with the lookup rule then the verifier each answered all 126 correctly. The multi-agent path missed 3 single-turn questions and 2 held-out follow-ups.
2. **Refusals and unsupported answers caught.** All three refused all 10. After the single agent with the lookup rule, the verifier rejected and flagged 2 answers that the check counts as correct, and caught no wrong ones, because there were none.
3. **Cost.** The rewrite adds a model call to every follow-up and added nothing on its own, and the verifier adds a model call to every answer. So the single agent with the lookup rule alone is the default.

Three paths answered all 126 correctly, so these sets can no longer tell the best paths apart. [Issue 16](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/16) proposes a harder set for the next decision.

**On the harder set in version 0.6.0** ([evaluation](../evaluation.md#the-harder-set)), on `local-gpu`, the default answered 58 of 63 correctly, and 61 after the hand audit. The multi-agent path answered 53, and 54 after the audit. At the median, the default made 3 model calls per question against 5, but took 5.5 seconds against 4.7 and used 3,707 tokens against 3,210. The single agent with the lookup rule and the rewrite answered 59, and 61 after the audit, for an extra model call per question at the median. So the default stands.

## Consequences

- **The lookup rule over-fetches.** The single agent now calls a tool for every question, and sometimes one more than it needs, such as a document search for a data question or the same tool twice. On the golden set the right tools were called for 16 of 23 questions rather than 22, and the median question used about twice the tokens of the single agent without the rule, and about a fifth more than the multi-agent path: 3,254 against 1,616 and 2,703. No answers were lost.
- **The default experience on `local-gpu` is simpler.** It no longer shows the plan, the steps of each agent or the verifier's verdict, and the **Resume** button appears only on the multi-agent path. Set `Chat:Mode` to `MultiAgent` to see them.
- **The multi-agent path stays.** It is built, tested and measured, and its claims stand. Splitting the work is worth it when agents need separate permissions, such as a data agent that alone can reach customer records, or when a long workflow must be resumed from a checkpoint after a failure. This workload has neither: five tools, one small dataset and a few documents, and answers that take seconds.
- **The verifier is not part of any default, and can be chosen with `Chat:Mode`.** On `local-gpu` it caught 19 of 20 seeded errors, but on the real sets in version 0.5.1 it found no wrong answers, because there were none, and wrongly flagged 2 correct ones. It is worth turning on for high-stakes answers, or with a weaker model that makes more mistakes for it to catch. After the single agent without the lookup rule, it turned invented follow-up answers into refusals rather than right answers. On `small` it caught 15 of 20, below the 80% bar, and rejected 2 of 10 good answers, so its verdicts there are not reliable.
- **An empty reply is handled, not prevented.** The local model can still end with no text. The fallback then answers from the evidence, and if that is empty too, the page says so and the verifier doesn't pass it. The fallback fired 2 times in 126 answers for the default path.
