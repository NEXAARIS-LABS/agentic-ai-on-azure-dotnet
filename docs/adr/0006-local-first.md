# 6. Run locally first

**Status:** accepted, December 2026

## Context

Anyone should be able to run the sample without an Azure subscription.

## Decision

Every stage must have a way to run locally at no cost, wherever the service allows it. Azure is chosen through configuration.

## Consequences

Contributors need no cloud account. A local model gives weaker answers than a hosted one, and behaviour specific to Azure still has to be tested in Azure.
