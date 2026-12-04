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

The chat answers only from the documents. The app finds the best passages and sends them with the question. Each one has a number, which the model puts in square brackets after the statement it supports. If the documents have no answer, the model says so.

The small default model is the weak point. I compared three models on 25 questions that are not in the golden set, with the passages shuffled so that guessing doesn't help:

| Model | Cited exactly the right passage | Notes |
|---|---|---|
| `llama3.2:3b` | 17 of 20 | Chosen |
| `gemma3:4b` | 9 of 20 | |
| `qwen3:4b` | 19 of 20, with an earlier version of the prompt | Wrote out its reasoning in nearly every reply, even with that turned off |

On the golden set, the chosen model still cites the wrong passage too often. See the [evaluation](evaluation.md) for the last result. A larger model in Foundry may do better, but that hasn't been tested.

## Token budget

The passages have their own limit, `Model:MaxContextTokens`, and the lowest-ranked ones are dropped first.

Only the newest messages that fit `Model:MaxHistoryTokens` are sent, and the latest message always is. Models count tokens differently, so the app uses an estimate: one token for every three bytes of text, plus five for each message.

## Traces

Each model call records `gen_ai.prompt.name` and `gen_ai.prompt.version`. Message content is never recorded.

## Add or change a prompt

1. Edit the file and raise its `version`. Git keeps the old text.
2. For a new prompt, add it and its variables to [PromptDefinition](../src/Application/Prompts/PromptDefinition.cs).
3. Add a question to the [golden set](../tests/IntegrationTests/golden-set.json) for the behaviour you want.
4. Run the tests below, and open a pull request.

## How a change is tested

**Unit tests** check that every prompt loads, renders and follows the structure. They run in CI.

**The golden set** sends real questions to Ollama with fixed passages, and checks properties of the replies, such as a word that must appear. It is skipped when Ollama isn't running, so CI does not run it. To run it, start Ollama on its usual port and then the tests:

```shell
docker run -d --name ollama -p 11434:11434 ollama/ollama
docker exec ollama ollama pull llama3.2:3b
dotnet test --project tests/IntegrationTests
```

**The evaluation** starts the whole app and asks 25 questions about the sample documents. It takes about five minutes and writes [evaluation.md](evaluation.md). To run it:

```shell
RUN_EVALUATION=true dotnet test --project tests/EvaluationTests
```

Replies vary, so run it a few times before you trust a change. A failure usually means the prompt needs work, not the test.
