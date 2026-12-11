# Plans for after the first Azure session

These pages are plans. Nothing in them is built. Each one says what is missing today and links the issues it would close.

They start after the first Azure session in the [runbook](../azure-runbook.md). That session hasn't run yet, so every Azure time and cost in these plans is an estimate until [Running on Azure](../azure-run.md) records real ones.

## How each plan is written

Each plan has the same parts:
- goal;
- design options;
- recommended option, or a comparison where the choice isn't made yet;
- cost estimate;
- risks;
- the tests that would prove it.

## Budget limits

Every cost estimate is checked against three limits:
- **£115 a month** at most;
- **about £7 a session**, the runbook's planning figure;
- **£20 a session as a hard stop**, at which the runbook tears down whatever is left to run.

Prices are list prices for UK South in GBP, read from the public Azure Retail Prices API (`https://prices.azure.com/api/retail/prices`, which needs no sign-in), with the date each was read. Discounts and free allowances on a particular subscription can make the real cost lower.

## The plans

In the order they are written:

| Plan | Goal | Status |
|---|---|---|
| [Park, resume, automatic expiry and status](park-resume-expiry.md) | Nothing keeps running and costing money between sessions | Written |
| Corpus v2 | A second corpus of openly licensed documents, beside the synthetic one | Planned, not written |
| [Event-driven ingestion](event-driven-ingestion.md) | A file added to or deleted from storage is indexed without starting a job by hand | Written |
| Upload from the chat page | Users with a role can upload a document, which is checked and approved before anyone can ask about it | Planned, not written |
| A governance stage | Close the gaps in [issue 81](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/81) and the governance items in [issue 78](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/78) | Planned, not written |
| A production-style environment | A per-session environment with private networking, in its own resource group, never running at the same time as the demo profile | Planned, not written |
