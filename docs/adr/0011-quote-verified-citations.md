# 11. Let code choose the source of a citation

**Status:** accepted, December 2026

## Context

In v0.3.0 the model wrote citation numbers into its answer. With the small local model, the answer was usually right, but the number often pointed to the wrong passage.

## Decision

Use two model calls:

1. The model streams its answer, without citations.
2. It then returns a quote for each statement, as structured output. Code looks for that quote in the passages that were sent.

A quote counts only if it is long enough to mean something, appears in a passage, and holds every figure in the statement. The header of a table counts with its rows. A statement without such a quote is marked "No supporting quote found".

The second call continues the same conversation, so the model doesn't read the passages again.

## Consequences

- We call these citations **quote-verified**, not proven. The quote is in the source, but that does not show that the statement follows from it. The verifier agent in stage 4 covers that.
- The answer appears as quickly as before. The citations follow when the second call finishes, which is slow without a graphics card.
- A correct statement can be marked as unsupported if the model misquotes.
- Tool calls and structured output don't work together in the small model, so stage 3 will keep them in separate calls.
