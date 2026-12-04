# 3. Call models through Microsoft.Extensions.AI

**Status:** accepted, December 2026

## Context

The same chat code has to work with a local model and with Microsoft Foundry.

## Decision

Write the use cases against `IChatClient` from Microsoft.Extensions.AI. Infrastructure decides which provider sits behind it.

## Consequences

Tests can use a fake client. The Application layer depends on this one Microsoft abstraction, which we accept rather than wrapping it in our own.
