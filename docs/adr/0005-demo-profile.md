# 5. Provide a free-tier demo profile

**Status:** accepted, December 2026

## Context

Private networking suits production, but it makes a sample expensive to try.

## Decision

Offer two profiles. **demo** uses free and consumption tiers. **secure** is meant to use private endpoints and a virtual network.

## Consequences

People can try the sample cheaply and still see the secure design. Both profiles have to be kept working as resources are added.

**Update, December 2026.** The secure profile's virtual network, private endpoints and private DNS are documented, not built in Terraform, and have never been deployed. The profile chooses paid tiers and turns public network access off, so its data services couldn't be reached by the apps. The web app, the API's ingress and API Management stay public in both profiles. It is validate-only. Building the private networking is [issue 58](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/58).
