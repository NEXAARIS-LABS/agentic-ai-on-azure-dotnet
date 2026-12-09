# 19. Keep conversation memory and checkpoints in Cosmos DB, with a checkpoint store of our own

**Status:** accepted, December 2026. Updated in version 0.6.0: each turn and run has an owner, and the run lease is in Cosmos DB.

## Context

Follow-up questions need the earlier turns of a conversation, and an interrupted run needs its checkpoints. Until stage 3, the page sent the whole conversation with each question, and nothing was kept.

## Decision

**Cosmos DB for NoSQL.** Locally the Linux emulator runs under Aspire, pinned to `vnext-EN20261123`, which also runs natively on ARM. Its published key isn't a secret. It serves plain HTTP on loopback: with a developer certificate, Aspire switches it to HTTPS, and on a computer without a trusted one, such as the CI runner, the client and the emulator then disagree. The method that turns this off, `WithoutHttpsCertificate`, is still marked experimental. In Azure, the API signs in with `DefaultAzureCredential`, key-based access is off, and the API's managed identity has the built-in Data Contributor role on the database only. The [Terraform module](../../infra/terraform/modules/cosmos/main.tf) uses the free tier in the demo profile, with 1000 RU/s shared by the containers and the account capped at that, so it costs nothing. A [policy](../../infra/policy/main.tf) denies Cosmos DB accounts with local authentication.

**Data model.**

| Container | Partition key | Item | Time-to-live |
|---|---|---|---|
| `conversations` | `/sessionId` | One per turn: the user who asked, the question, the final answer and when it was saved | 24 hours |
| `checkpoints` | `/runId` | One per checkpoint: its parent, a sequence number and the state as JSON. One `owner` item: the user who started the run. While the run executes, one `lease` item. | 1 hour, and deleted when the run completes. The lease: 60 seconds, renewed every 20. |

A conversation is read from one partition, newest turns first, at most 20, and then trimmed to the token budget. Only the asking user's turns are read, so a session id on its own gives nobody else's conversation. A run can only be resumed by the user who started it. For anyone else it is reported as not found, the same as a run that doesn't exist. The memory keeps no passages, rows, tool arguments or verdicts. Checkpoints do hold evidence, including rows, because a run can't resume without it, so they expire after an hour and are deleted as soon as the run completes.

`POST /chat` now takes a session id and the new message, rather than the whole conversation. The session id is a random 128-bit value. Stage 5 ties each turn and run to the signed-in user.

**The run lease.** A run can't be resumed while it is still executing, on any instance of the API. The instance that starts or resumes a run creates its `lease` item, and Cosmos DB refuses a second one with 409, so a resume elsewhere gets 409 Conflict. The holder renews the lease every 20 seconds and deletes it when the reply ends. If the instance stops, nobody renews it, it expires within 60 seconds, and the run can be resumed. A lease is never held for longer than a question can take plus a minute, so a reply that is never read can't hold its run.

**Our own checkpoint store.** Agent Framework's Cosmos DB package, `Microsoft.Agents.AI.CosmosNoSql`, is only available as a preview (1.28.0-preview), and this repo uses stable packages only. The [store](../../src/Infrastructure/Memory/CosmosRunStore.cs) builds on the stable `JsonCheckpointStore` base class in `Microsoft.Agents.AI.Workflows` instead. It is about 100 lines, and keeps the store's contract that checkpoints come back oldest first.

**Ports.** `IConversationMemory`, `IRunStore` and `IRunLeases` are in Application. The Cosmos DB adapters, and in-memory ones for tests, are in Infrastructure.

## Consequences

- Follow-up questions work on both paths, and a stopped multi-agent run resumes from its last checkpoint. The single agent has no checkpoints.
- The [data tests](../../tests/DataTests/CosmosMemoryTests.cs) run the adapters against the emulator in CI. They cover the item expiry, a run that resumes from a Cosmos DB checkpoint, one user's turns kept from another, and two instances sharing a run's lease.
- The memory is not encrypted with a customer-managed key, and the account is reachable over the internet in the demo profile, with Entra ID still required. Private endpoints are documented for the secure profile, not built ([issue 58](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/58)).
- When the preview package becomes stable, it could replace the store.
- The lease works across instances, so Container Apps can scale the API out in stage 6. Until version 0.6.0 it was kept in the API's memory and only worked with one instance ([issue 13](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/13)).
- Two users can write turns under the same session id, each seeing only their own. Session ids are random, so that only happens if one is shared.
