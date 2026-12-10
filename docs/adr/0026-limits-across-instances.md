# 26. Count the questions-a-minute limit in Cosmos DB, across every instance

**Status:** accepted. Version 1.0.0. December 2026.

## In short

The questions-a-minute limit used to be counted in each API instance's memory, so two instances allowed twice as many questions. It is now counted in a Cosmos DB `limits` container that every instance shares, as the daily token budget already was. The window is each minute in UTC.

## Context

Stage 5 left two gaps for stage 6 to close: the rate limit and the token budget must be counted across instances ([decision 21](0021-sign-in-and-roles.md)). In Azure, Container Apps can run more than one instance of the API.

The token budget was already counted in Cosmos DB, in a `usage` container. But the Terraform didn't create that container, only the AppHost's emulator did, so in Azure the budget would have failed at the first question. The rate limit used ASP.NET Core's sliding window limiter, which keeps its counts in memory.

API Management also limits each user, but only in front of the API. The API's own limit is the one that holds wherever the API is called from.

## Decision

- **A shared count per user per minute.** One Cosmos DB item per user per minute (`limits` container, partitioned by user id). Each request adds one with a patch, which returns the new total, so requests arriving at the same time on different instances are all counted. The item expires after two minutes.
- **The same ASP.NET Core rate limiter pipeline.** A small `RateLimiter` asks the counter on each request and refuses with 429 once the count passes the limit. The counter returns the end of the minute it counted, and `Retry-After` is the whole seconds until then, at least one, so a slow answer from the store never gives a time already passed. The middleware tries a limiter without waiting first; this one never grants a request that way, so every request goes through the counter.
- **The same code locally.** Locally the counter is in the Cosmos DB emulator, and in the integration tests it is in memory, so the tests exercise the limiter through the real middleware.
- **A fixed window, not a sliding one.** Each minute in UTC starts again from zero. A user could send up to twice the limit across the turn of a minute. That is accepted: the limit is there to stop one user spending heavily, and the daily token budget caps the total.
- **Terraform creates both containers**, `usage` and `limits`, with the same partition keys and expiry as the emulator.

## Consequences

- Adding instances no longer raises either limit.
- Each question costs one more Cosmos DB write, a few request units, within the free tier's 1,000 RU/s.
- If Cosmos DB can't be reached, the limiter fails and the request gets 500. The chat needs Cosmos DB for its memory anyway.
- The limits still aren't a hard cap on spending: tokens are counted when a reply ends, so replies already running can go over the budget.
