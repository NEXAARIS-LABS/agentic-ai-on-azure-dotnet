# 9. Keep the document index in Postgres locally and in Azure AI Search in the cloud

**Status:** accepted, December 2026

## Context

Search has to work on a laptop at no cost, and in Azure without the semantic ranker, which the Free tier may not offer. It needs to match meaning as well as exact words, and the code should not depend on one database.

## Decision

- Use `Microsoft.Extensions.VectorData`, with the Community Toolkit connectors for Postgres and Azure AI Search. One piece of code creates, fills and cleans either index.
- Write the searches ourselves, because the connectors fall short there:
  - The Postgres connector needs every word of a question to match. We search by meaning through the connector and by keyword in SQL, then merge the lists with reciprocal rank fusion.
  - The Azure AI Search connector has no setting for the semantic ranker. We query through Microsoft's SDK, where the service merges the lists itself. The ranker is off unless it is turned on.
- Keep `Azure.Search.Documents` on version 11, because the connector was built for it.

Qdrant was considered for local use, but its connector's keyword results are not ranked.

## Consequences

The same record type describes both indexes. The Azure half has been written and tested on its own, but never run against Azure. Embeddings have 768 dimensions, and changing that means creating a new index.
