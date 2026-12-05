# 18. Plan once, hand off evidence as data, and check the answer with a separate verifier

**Status:** accepted, December 2026

## Context

An orchestrator can hand work to specialists in several ways. In a handoff workflow, each agent decides who goes next, so a document or a ticket that one agent reads can steer the next handoff. In a group chat, the agents talk to each other, so one agent's words become another's instructions.

The data in this app includes text written by customers, such as support ticket subjects, and one ticket holds a prompt injection on purpose.

## Decision

**Orchestrator–worker with a fixed plan.**

- The orchestrator plans from the question and the earlier turns only, before any document or row has been read. It returns structured JSON: up to three steps, each naming a specialist and a task, in order.
- Nothing a specialist finds can add a step or change the order. This is the main defence for the handoffs.
- The specialists run one at a time. A later step sees an earlier step's results as JSON in a message of its own, so a question such as "parking at the station of X's latest hire" can ask the data agent first and the retriever second.

**Least privilege for each agent.** The retriever has only `search_documents`. The data agent has only the four read-only data tools. The orchestrator and the verifier have no tools. Each specialist has at most two rounds of tool calls.

**Only tool results cross a handoff.** What a specialist writes is dropped. Only the results of the tools it called pass on, as numbered sources in JSON. Text from a document or a row stays a JSON string at every handoff, and a [unit test](../../tests/UnitTests/AgentChatUseCaseTests.cs) checks this with a ticket aimed at the orchestrator and the verifier.

**Maker–checker.** The orchestrator writes the answer, and the verifier, with its own prompt, checks each statement against the passages and rows, figures included. It gives each statement a verdict: supported, wrong figure, not in the sources, or wrong source. If any statement is rejected, the answer is written once more with the reasons, and checked again. If it still fails, it is shown flagged. The code-based quote check from stage 2 still runs afterwards.

**Hard limits.** At most 3 steps, 2 tool rounds per step, 40,000 tokens and 4 minutes for a question, and 2 minutes for a step. When a limit is reached, no new step or retry starts, and the answer is written from what was found. The cancellation token reaches every model and tool call.

**Failures.** If a specialist or its tools fail, or a step times out, the other steps still run and the page says which part was unavailable. If the orchestrator can't plan, both specialists are asked.

## Consequences

- An injection in a document or a row can't change who is asked or in what order. It can still reach the answer and the verifier as data, so Prompt Shields arrive in stage 5.
- A fixed plan can't react to what a step finds. A question that needs a second look-up based on the first result gets only the steps planned at the start.
- The multi-agent path makes more model calls than the single agent: a plan, at least one call for each specialist, the answer and the check, and a second answer and check after a rejection. The [evaluation](../evaluation.md) puts the two paths side by side, with model calls, tokens and time.
- The verifier is another model call on the same model, so it can miss what the writer missed. Its catch rate on answers with known errors is published, together with how many good answers it rejects.
- The retry after a rejection gets each rejected statement and the kind of error, as data, but not what the evidence actually says. The verifier returns a verdict, not the correct figure or the source that holds it, so the second answer has to find them again. [Issue 10](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/10) proposes that the verifier return them. It will be decided after stage 5.
