# Prompt engineering

Prompts are part of the product, so they are versioned, reviewed and tested like code. Each one is a file in [prompts](../prompts).

## Prompt files

The front matter describes the prompt and the model settings it was written for:

| Field | Meaning |
|---|---|
| `id` | The name the code uses |
| `version` | Goes up with every change, and appears in traces |
| `purpose`, `owner` | What it is for, and who looks after it |
| `temperature`, `top_p` | Optional. Not sent when `Model:AcceptsSampling` is `false`, because some reasoning models reject them. |
| `max_output_tokens` | The longest reply allowed |

The body has five headings, always in this order: Role, Scope, Rules, Output format and Refuse. Variables are written as `{{name}}`.

The app doesn't start if a prompt it needs is missing, a setting is invalid or a variable has no value.

## Keep user input out of the instructions

- Variables are for values the application controls, such as a limit. Never put user input in one.
- User input always goes in a user message. When the input is material to work on, such as a conversation to summarise or the passages found for a question, it is sent as JSON so it can't break out of its place.

This lowers the risk of prompt injection but does not remove it. With `llama3.2:3b`, instructions hidden in a conversation still changed the summary in 6 of 24 attempts. Treat model output as untrusted, and don't rely on a prompt for security.

## Structured output

[SummaryUseCase](../src/Application/SummaryUseCase.cs) returns a typed C# record. It sends the model a JSON schema, checks the reply, and says what was wrong if it has to ask again. It gives up after three attempts. Try it with `POST /chat/summary`, which takes the same body as `POST /chat`. The conversation can also end with a reply.

## Grounded answers

The chat answers only from the documents and the business data. Since stage 3, the model chooses: it gets document search and the data tools, and calls the ones it needs. If neither has the answer, it says so.

A second call then asks the model for one quote for each statement, and [code](../src/Application/Citations/QuoteVerifier.cs) finds the passage that holds the quote. The model doesn't choose the source, because small models often choose the wrong one. [This decision](adr/0011-quote-verified-citations.md) has the details.

The [evaluation](evaluation.md) shows how well this works, and [this decision](adr/0012-local-model-profiles.md) compares the local models.

## Tool descriptions

The model chooses tools from their names and descriptions, so these are prompts too. Each tool has a file in [prompts/tools](../prompts/tools), with an `id`, a `version`, a `purpose`, an `owner`, and a description for each parameter. The MCP server and the chat read them at start-up, and the MCP server refuses to start if a tool's parameters don't match its file.

- Name tools after what they do, in lower case with underscores, such as `list_orders`.
- Say what a tool returns and when to use it, in one or two sentences.
- Say when text in the results comes from customers, so the model treats it as data.

Tool results are sent to the model as a JSON object, and a data result becomes a small table with the tool name and the row count. Send an object, not a JSON string: OllamaSharp wraps each result in JSON of its own, so a string is encoded twice, and `gemma4:26b` then often gave an empty reply. Ollama also needs the tool's name with its result, which OllamaSharp 5.5.2 leaves out, so a small HTTP handler adds it. [This decision](adr/0016-tool-calling-model.md) has the details. The quote check searches it in the same way as a passage, so "16 open tickets" can be verified against the row it came from.

The model gets at most `Model:MaxToolRounds` rounds of tools, four by default. After the last one, the tools are taken away. The local model can still ask for one more search, and its reply then has no text, so one final call answers from the evidence, sent as data, with the answer prompt and no tools. If that is empty too, the page shows the refusal with a notice, and the verifier reports the answer as not checked. This was found in version 0.5.1 by replaying a question that should be refused, and fixed in code, with no prompt changed.

Change prompts and descriptions only in response to the [tuning set](../tests/EvaluationTests/tuning-set-tools.json), never the golden sets or the [held-out set](../tests/EvaluationTests/held-out-set-tools.json), so the evaluation stays a fair test. Version 6 of the chat prompt broke this rule, and the [evaluation page](evaluation.md) says what that means for the version 0.4.0 results.

## Agent prompts

Each agent on the multi-agent path has its own prompt in [prompts/agents](../prompts/agents), with the same front matter and headings:

| Prompt | Agent | What it does |
|---|---|---|
| `orchestrator` | Orchestrator | Plans which specialists to ask, in what order, and with what task. It holds the handoff rules. Its output is JSON with at most `Agents:MaxSteps` steps. |
| `retriever` | Retriever | Searches the documents for its task. It can only call `search_documents`. |
| `data` | Data agent | Looks up customers, hires and tickets for its task. It can only call the data tools. |
| `answer` | Orchestrator | Writes the answer from the evidence the specialists found. |
| `verifier` | Verifier | Checks each statement against the evidence, figures included, and returns a verdict for each as JSON. |

The plan is made from the question and the earlier turns only, before anything is read. Evidence passes between agents only as JSON in a message of its own, and what a specialist writes is dropped. [Decision 18](adr/0018-orchestrator-and-verifier.md) explains why.

The agents' prompts are changed only for the [agents tuning set](../tests/EvaluationTests/tuning-set-agents.json) and the [verifier tuning set](../tests/EvaluationTests/verifier-tuning-set.json). The multi-turn set and the verifier set are held out, and were committed before the first agent prompt was written.

| Change | Why | Tuning set before | After |
|---|---|---|---|
| `answer` version 2: stop saying where facts came from, and never write a tool's name | With version 1, 6 of 16 answers in the agents tuning set named a tool, such as "according to list_orders". The tuning set checks for tool names, because the prompt already forbade mentioning tools. | 10 of 16 correct | 16 of 16 correct |
| `verifier`: no change | It caught all 5 seeded errors in its tuning set, each on the right statement, and rejected none of the 3 good answers. | | |

## Single agent experiments (version 0.5.1)

In version 0.5.0, the multi-agent path answered far more follow-up questions than the single agent. The multi-agent prompts say that earlier answers are not evidence, and the single agent's prompt doesn't. Version 0.5.1 tested whether that rule, or rewriting the follow-up first, closes the gap without the agents. Each is a setting:

| Variant | Settings | What changes |
|---|---|---|
| A | `Chat:LookupRule` | The single agent uses [`chat-lookup`](../prompts/chat-lookup.md), which is version 6 of `chat` with one more rule: earlier answers are not evidence, so use the tools again for every question. |
| B | `Chat:RewriteFollowUps` | Before the single agent answers a follow-up, [`rewrite`](../prompts/rewrite.md) rewrites it so that it makes sense on its own, from the earlier turns sent as data. The earlier turns stay in the conversation. If the rewrite fails or returns more than one line, the question is kept as it was. |
| C | Both | Both of the above. |

**The tuning case for the lookup rule** is `four-mixed-turns` in the agents tuning set. On `local-gpu`, the single agent with version 6 called no tool on its turns 2 to 4. It said it couldn't find how fast a Kestrel goes, invented a rule for the accident book, and gave the price of a Wren for two hours as £12 rather than £5. Three more follow-ups in the tuning set failed the same way. It answered 10 of the 16 turns correctly.

A [new held-out multi-turn set](../tests/EvaluationTests/multi-turn-held-out-set.json) was committed before any variant was built. The version 0.5.0 multi-turn set is reported as seen.

| Change | Why | Tuning set before | After |
|---|---|---|---|
| `chat-lookup` version 1: version 6 of `chat`, plus "Earlier answers in the conversation are not evidence. Use the tools again for every question" | The single agent's follow-up misses on `four-mixed-turns` and three other tuning conversations | Single agent: 10 of 16 correct | A: 14 of 16. C: 13 of 16 |
| `rewrite` version 1 | To test whether the misses come from not knowing what "that bike" refers to | Single agent: 10 of 16 | B: 10 of 16, the same misses. Even follow-ups that stand alone, such as "How many bikes does Castle Gate have?", got no tool call. |
| `chat-lookup` version 2: "Call at least one tool for every question before you answer, including a short follow-up, even if the conversation seems to answer it already", in the words of the orchestrator's rule | A and C still answered two follow-ups without a tool | A: 14 of 16. C: 13 of 16 | A: 15 of 16. C: 16 of 16. What was left were extra searches, not missing ones. |

The prompts were then frozen for the evaluation: `chat-lookup` version 2 and `rewrite` version 1.

**What the evaluation found.** The lookup rule closed the gap, and the rewrite added nothing. On `local-gpu`, after the empty-reply fix, the single agent with the lookup rule answered all 36 turns of the held-out multi-turn set correctly, against 24 without it and 34 from the multi-agent path. The rewrite alone answered 24. So the lookup rule is now on by default on every profile, and the rewrite stays off ([decision 20](adr/0020-default-chat-path.md)). The rule's cost is over-fetching: an extra search or a repeated call on some questions, and about twice the tokens.

## Token budget

The passages have their own limit, `Model:MaxContextTokens`, and the lowest-ranked ones are dropped first.

Only the newest messages that fit `Model:MaxHistoryTokens` are sent, and the latest message always is. Models count tokens differently, so the app uses an estimate: one token for every three bytes of text, plus five for each message.

## Traces

Each model call records `gen_ai.prompt.name` and `gen_ai.prompt.version`. Each tool call records the tool name, and the MCP server adds `agenticai.tool.version`, the version of the description. Message content, tool arguments and tool results are never recorded.

## Add or change a prompt

1. Edit the file and raise its `version`. Git keeps the old text.
2. For a new prompt, add it and its variables to [PromptDefinition](../src/Application/Prompts/PromptDefinition.cs).
3. Add a question to a tuning set for the behaviour you want, never to a golden or held-out set.
4. Run the tests below, and open a pull request.

## How a change is tested

**Unit tests** check that every prompt loads, renders and follows the structure. They run in CI.

**The golden set** sends real questions to Ollama with fixed passages, and checks properties of the replies, such as a word that must appear. It is skipped when Ollama isn't running, so CI does not run it. To run it, start Ollama on its usual port and then the tests:

```shell
docker run -d --name ollama -p 11434:11434 ollama/ollama
docker exec ollama ollama pull llama3.2:3b
dotnet test --project tests/IntegrationTests
```

**The evaluation** starts the whole app and asks the golden set for the tools, the held-out set, the 25 questions about the documents, the multi-turn set, and the held-out multi-turn set. It takes 10 minutes to two hours, depending on the profile and the path, and adds a column to [evaluation.md](evaluation.md). Give it a name for the run, and choose a profile and a path in the same way as for the app. `CHAT_MODE` is required. Use a name that isn't in the results folder already, because a run with the same name, profile and path replaces the saved results:

```shell
CHAT_MODE=SingleAgent CHAT_VARIANT=lookup-rule RUN_EVALUATION=my-run dotnet test --project tests/EvaluationTests
Ollama__Mode=Gpu Ollama__Profile=local-gpu CHAT_MODE=MultiAgent RUN_EVALUATION=my-run dotnet test --project tests/EvaluationTests
```

It records the model calls and tokens for each question, whether the models ran on the graphics card, and how much of its memory was in use. With `CHAT_MODE=SingleAgent`, `CHAT_VARIANT` chooses one of the version 0.5.1 experiments: `lookup-rule`, `rewrite` or `rewrite-lookup-rule`.

**The verifier check** gives the verifier the held-out answers with known errors, and the good ones, through the app's own model client:

```shell
Ollama__Mode=Gpu Ollama__Profile=local-gpu RUN_VERIFIER=my-run dotnet test --project tests/EvaluationTests
```

**Tuning runs** use `RUN_AGENT_TUNING` for the agents tuning set and `RUN_VERIFIER` with `VERIFIER_SET=tuning` for the verifier tuning set. Give each one a label for the prompts being tried, such as `"prompts v2"`.

To compare models, set `RUN_TUNING=1` instead. It asks the tuning set, and adds the model to the comparison on the same page.

The page is always written from the saved runs in `tests/EvaluationTests/results`, never by hand. A test fails if it doesn't match them. To write it again without asking the models anything, run:

```shell
WRITE_EVALUATION_PAGE=1 dotnet test --project tests/EvaluationTests
```

Replies vary, so run it a few times before you trust a change. A failure usually means the prompt needs work, not the test.
