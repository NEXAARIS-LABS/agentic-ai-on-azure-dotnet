# 16. Keep gemma4:26b for tool calling

**Status:** accepted, December 2026

## Context

Since stage 3, the model chooses tools: document search and four data tools. [Decision 12](0012-local-model-profiles.md) chose the local models with made-up tools, and said that stage 3 would measure the real ones.

## Decision

Keep the profiles as they are: `gemma4:26b` for `local-gpu`, and `llama3.2:3b` for `small`. Reasoning stays off.

### How the model was chosen

Four models answered the 13 questions in the [tuning set](../../tests/EvaluationTests/tuning-set-tools.json), which is kept apart from the golden set. All ran through the whole app, with the same prompts and tool descriptions, on the same RTX 5090 Laptop card (24 GB), one at a time. The [evaluation page](../evaluation.md) shows each run.

| Model | Right tools | Right arguments | Correct answer | Median time for the answer |
|---|---|---|---|---|
| `gemma4:26b` (chosen) | 13 of 13 | 6 of 6 | 13 of 13 | 1.7 seconds |
| `gpt-oss:20b` | 12 of 13 | 6 of 6 | 13 of 13 | 1.8 seconds |
| `qwen3.6:27b` | 12 of 13 | 5 of 6 | 12 of 13 | 2.8 seconds |
| `llama3.2:3b` | 9 of 13 | 5 of 6 | 8 of 13 | 0.6 seconds |

These are small tests, so a difference of one means little. "Right arguments" covers only the 6 questions that expect arguments, so it is an even smaller sample. `gpt-oss:20b` was almost as good, and its only mistake was an extra lookup. `gemma4:26b` was already the `local-gpu` model, and nothing here justifies a change.

`llama3.2:3b` stays as the `small` model, because it runs on any computer. It struggles with questions that need two tools, sometimes sends the word "null" as an argument, and read "returned 20 rows, more matched" as a total. The tool descriptions were not changed to work around one model.

### What the first golden run found

The first run of the golden sets on `local-gpu` found two problems. That run is kept on the evaluation page, labelled "prompt v5".

1. **The model didn't search for staff policies.** It answered questions about leave or expenses with "not found", without calling `search_documents`. The prompt and the tool's description only mentioned prices and bikes, so the model had no reason to think the documents covered policies. Version 6 of `prompts/chat.md` describes what the documents hold and says to search before saying that something wasn't found. Version 2 of the search description lists the kinds of document. Both say what is true of the documents and favour no model. Three staff policy questions were added to the tuning set, never to the golden set, to check the change.

   This change was made in response to five specific golden questions, and the topics the new texts list match them. So the golden results since then are not a clean held-out measure, especially for the documents set. A [held-out set](../../tests/EvaluationTests/held-out-set-tools.json) of 10 new questions was written after the change and before any run, and is reported separately on the [evaluation page](../evaluation.md). From here on, prompts and tool descriptions change only in response to the tuning set.
2. **Some answers were empty.** Asked about open tickets, `gemma4:26b` returned nothing about four times in five. Ollama logs showed that only a random call id changed between the requests that worked and those that didn't. Two faults in how the tool results were sent caused it, and neither is specific to one model:
   - The app returned each tool result as a JSON string, and OllamaSharp wraps results in JSON of its own, so the result was encoded twice. The tools now return a JSON object. Replaying a logged request with ten call ids gave 8 empty replies with the old encoding and none with the new one.
   - OllamaSharp 5.5.2 doesn't send the tool's name with its result, although Ollama's API accepts it. Without it, a quarter of replies were still empty. A small HTTP handler, `OllamaToolNameHandler`, adds the name until [the fix in OllamaSharp](https://github.com/awaescher/OllamaSharp/pull/405) is released. [Issue 6](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/6) tracks removing it. With both changes, 12 attempts at the same question all gave an answer.

On the 16 questions of the tuning set, after both changes:

| Model | Right tools | Right arguments | Correct answer | Median time for the answer |
|---|---|---|---|---|
| `gemma4:26b` | 16 of 16 | 6 of 6 | 16 of 16 | 1.8 seconds |
| `llama3.2:3b` | 11 of 16 | 4 of 6 | 9 of 16 | 0.6 seconds |

The changes didn't help `llama3.2:3b`. Its mistakes are the same kinds as before.

### The version 0.4.0 results

On 5 December 2026, after both changes, with the [evaluation page](../evaluation.md) showing every run:

| Profile | Set | Right tools | Right arguments | Correct answer |
|---|---|---|---|---|
| `local-gpu` | Golden | 22 of 23 | 10 of 10 | 23 of 23 |
| `local-gpu` | Held-out | 8 of 10 | 4 of 4 | 10 of 10 |
| `small` | Golden | 16 of 23 | 8 of 10 | 13 of 23 |
| `small` | Held-out | 8 of 10 | 2 of 4 | 9 of 10 |

- `gemma4:26b` and the embedding model ran entirely on the graphics card throughout, according to `ollama ps` sampled every 10 seconds. The card had at most 19.7 of 23.9 GiB in use, against 0.2 GiB before the models loaded. Nothing spilled to the processor, so no smaller model was needed for comparison.
- All three tool mistakes on `local-gpu` were the same: on questions that need a customer's latest hire, the model looked the customer up with `find_customer` before calling `list_orders`. The extra lookup is harmless, and the answers were right, but the sets don't allow it, so it counts as wrong.
- An earlier run that day was replaced because its memory figures were wrong (Ollama's sizes; see the evaluation page). It had the same tool choice, 22 of 23 and 8 of 10, but one empty reply, to "What are the open support tickets about?", so 22 of 23 correct answers on the golden set. In five more passes of the 23 golden questions, and 30 more of that question, no reply was empty. Since the fixes, that is one empty reply in about 175 answers given after a tool call.
- `small` is published as measured. It can't combine two tools, sometimes drops "not" from "This was not found", and answers some questions the documents don't cover.

## Consequences

- The 80% bar for tool choice applies to `local-gpu`. It is met on the golden set (22 of 23) and exactly met on the held-out set (8 of 10). The `small` results are published as they are.
- "Right arguments" covers only the questions that expect arguments: 10 golden, 4 held-out and 6 tuning. These are small samples.
- The two models that weren't chosen were removed after the test.
- Every evaluation question starts a new conversation, so later turns aren't measured. In a browser check for version 0.4.1, `local-gpu` stopped calling tools from the third question of one conversation. It answered three questions from memory, and two of the answers were wrong. The quote check marked all three as having no supporting quote. Stage 4 adds a multi-turn set to measure this.
