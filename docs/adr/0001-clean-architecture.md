# 1. Use Clean Architecture

**Status:** accepted, December 2026

## Context

The system will connect to several models, data stores and Azure services over its seven stages. Those choices will change more often than the rules of a conversation.

## Decision

Split the code into Domain, Application and Infrastructure, with dependencies pointing inwards. The API and the web app sit on the outside.

## Consequences

Providers can be swapped without touching the use cases. The cost is more projects than a sample this size strictly needs. Architecture tests fail the build if a dependency points the wrong way.
