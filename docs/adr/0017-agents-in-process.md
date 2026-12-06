# 17. Run the agents in this process with Microsoft Agent Framework

**Status:** accepted, December 2026

## Context

Stage 4 splits the work of answering a question between four agents: an orchestrator that plans and writes the answer, a retriever that searches the documents, a data agent that calls the MCP tools, and a verifier that checks the answer. The agents need a framework for running them, for passing work between them, and for saving their progress.

The choices were to host the agents in Microsoft Foundry's agent service, or to run them in the API with a library. Foundry's agents run in Azure, so they can't run locally at no cost, and stage 4 must run on a laptop with Ollama.

## Decision

The agents run in the API's own process, with Microsoft Agent Framework 1.28.0 (`Microsoft.Agents.AI` and `Microsoft.Agents.AI.Workflows`). Foundry or Ollama supplies only the models, through the same `IChatClient` as before.

- Each agent is a `ChatClientAgent` with its own prompt from `prompts/agents`, wrapped in an `OpenTelemetryAgent` with sensitive data off.
- The steps are a workflow built with `WorkflowBuilder`: plan, then one specialist step at a time, then answer, then verify. See [decision 18](0018-orchestrator-and-verifier.md).
- The workflow saves a checkpoint after each step with a `CheckpointManager`, so a run that stops resumes without repeating finished steps. See [decision 19](0019-cosmos-db-memory.md).
- The orchestration lives in the Application layer, next to `Microsoft.Extensions.AI`, which it already used. The [architecture test](../../tests/ArchitectureTests/DependencyRuleTests.cs) allows `Microsoft.Agents.AI` there and nothing else new. Cosmos DB stays in Infrastructure, behind ports.
- The stage 3 single agent stays, and `Chat:Mode` chooses between `SingleAgent` and `MultiAgent`. It is the baseline the multi-agent path is measured against.

## Consequences

- The agents run locally at no cost, and in Azure the same code runs in the API's container app.
- Agent Framework is a new dependency of the Application layer. Its `OpenTelemetryAgent` constructor that takes `autoWireChatClient` is marked experimental, so the standard constructor is used.
- Foundry's agent service and its hosted tools are not used. Moving to it later would replace the workflow, not the prompts or the tools.
