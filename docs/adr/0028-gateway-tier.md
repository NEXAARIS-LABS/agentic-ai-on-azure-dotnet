# 28. API Management Basic v2 as the gateway

**Status:** accepted. Version 1.0.0. December 2026.

## In short

API Management Basic v2 sits in front of the API and the models. It costs about £3.76 a day (£0.157 an hour) for as long as it exists, whatever the traffic, so it is torn down after each session. Consumption, the cheaper tier, can't carry the streamed chat. Azure AI Gateway isn't used until its prices are published.

## Context

The published architecture puts API Management in front of the agents as the AI gateway: sign-in, quotas and token limits. The chat streams its replies, which can take minutes on the multi-agent path.

## Options

| Option | Cost | Streams | Per-user limit | Token limit | Verdict |
|---|---|---|---|---|---|
| Consumption | £0.0267 per 10,000 calls, after a free allowance | No: it doesn't support long-running connections, and cuts a request at 30 seconds | No `rate-limit-by-key` | No `llm-token-limit` | Can't carry the chat |
| **Basic v2** | **£0.157 an hour, about £3.76 a day, 10 million calls included** | **Yes** | **Yes** | **Yes** | **Chosen** |
| Standard v2 | £0.731 an hour, about £17.55 a day | Yes | Yes | Yes | Nothing it adds is needed here |
| Azure AI Gateway | Not published: the pricing page returns 404. Microsoft's announcement gives a free allowance and $500 a month per gateway from 1 January 2027, with no regional prices | Not checked | Not checked | Not checked | Documented only, until the pricing page exists |

Prices are from Microsoft's Retail Prices API, in pounds, for UK South, checked on 8 December 2026.

## Decision

- **Basic v2, one unit**, with a user-assigned managed identity.
- **The chat API**, at `/agents`, in front of the API, for the web app and the evaluation. It checks the caller's Entra token for the API, limits each user or test client by its `oid` claim, and passes replies on as they stream (`buffer-response="false"`). The API checks the roles and keeps its own limits.
- **The models API**, at `/models`, in front of Foundry, with only the two operations the apps use. It accepts only the API's and the indexer's managed identities, with a token for Foundry (`https://ai.azure.com`). The gateway then calls Foundry with its own identity, which is the only one with a role on Foundry.
  - **Chat completions:** each caller has a token limit a minute and a daily token quota (`llm-token-limit`, 6 million by default), a hard stop on a session's model cost. Each caller's tokens are recorded as a metric (`llm-emit-token-metric`).
  - **Embeddings:** the LLM policies support chat completions and responses, not embeddings, so each caller has a limit of 120 calls a minute instead. The embedding deployment's quota of 50,000 tokens a minute bounds their cost, at $0.02 per million tokens.
- **Logging without content.** The gateway logs to Application Insights with its managed identity, with no headers and no bodies, so no tokens, prompts or replies are logged.
- **A warning wherever it is created.** The README's deploy section opens with the cost, and the deploy script prints it, with the teardown command, when it finishes or stops part-way.

## Consequences

- A session costs about £0.94 for six hours of gateway. Left running, it would use the whole £114 monthly credit in a month.
- Every model call goes through the gateway, so its daily token quota caps the chat model's cost whatever the apps do. Embeddings are capped by their deployment's quota instead.
- On a streamed reply, the gateway estimates the tokens rather than reading them from the reply, so the limits are approximate.
- The token metric's dimensions need custom metrics with dimensions turned on in Application Insights. That is checked on Azure, not in the Terraform.
- API Management is purged when it is destroyed, so its name is free again at once.
