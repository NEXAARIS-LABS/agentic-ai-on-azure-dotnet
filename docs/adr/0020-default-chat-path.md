# 20. Make the multi-agent path the default, provisionally

**Status:** provisional, December 2026. To be confirmed or changed after version 0.5.1.

## Context

Three paths answer questions, chosen by `Chat:Mode`: the single agent (`SingleAgent`), the single agent followed by the verifier (`SingleAgentVerified`), and the multi-agent path (`MultiAgent`). All three have the same conversation memory. The rule for choosing the default is best accuracy first, then cost.

The [version 0.5.0 evaluation](../evaluation.md) gives these correct answers:

| Profile | Set | Single agent | Single agent, then the verifier | Multi-agent |
|---|---|---|---|---|
| `local-gpu` | Single-turn sets (53) | 51 | 48 | 50 |
| `local-gpu` | Multi-turn set (32) | 20 | 21 | 32 |
| `local-gpu` | All four sets (85) | 71 | 69 | 82 |
| `small` | Single-turn sets (53) | 40 | Not run | 37 |
| `small` | Multi-turn set (32) | 15 | Not run | 20 |
| `small` | All four sets (85) | 55 | Not run | 57 |

By median on the golden set, the multi-agent path took 2.5 times the model calls of the single agent on both profiles, 1.7 times the tokens on `local-gpu` and 2.4 times on `small`, and 2.5 times the time on `local-gpu` and 3.5 times on `small`: 3.7 seconds rather than 1.5, and 42 seconds rather than 12.

## Decision

The multi-agent path is the default, set in the [AppHost settings](../../src/AppHost/appsettings.json). It has the most correct answers overall on both profiles, so the accuracy rule picks it before cost is considered. The other two paths stay selectable.

This is provisional, for three reasons:

- **The gain is all on follow-up questions.** On one-off questions, the single agent is as accurate or more accurate, and much cheaper.
- **The gain may come from a prompt rule, not from the split.** The multi-agent prompts say that earlier answers are not evidence, and the single agent's prompt doesn't. The single agent's misses are follow-ups where it called no tool. Version 0.5.1 tests that rule, and a rewrite of the follow-up, on the single agent.
- **The multi-turn set is no longer held out**, because its failures were read to explain the gap. Version 0.5.1 decides on a new held-out set.

## Consequences

- The default costs more: about two and a half times the model calls and time on `local-gpu`, and three and a half times the time on `small`.
- On `small`, the multi-agent path answers fewer one-off questions correctly, because the small model plans badly. Someone who mostly asks one-off questions on a laptop without a graphics card may prefer `SingleAgent`.
- On `small`, the verifier caught 15 of 20 seeded errors, below the 80% bar. On `local-gpu` it caught 19 of 20.
- If version 0.5.1 shows that the single agent with the lookup rule matches the multi-agent path on the new held-out set, the default goes back to a single agent, because it is cheaper.
