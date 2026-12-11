# Plan: park, resume, automatic expiry and status

**Status: a plan. None of it is built.** Today a session ends when someone runs the teardown in the [runbook](../azure-runbook.md). Nothing ends a session that has been forgotten.

Part of the [plans for after the first Azure session](after-first-azure-session.md). Prices are list prices for UK South in GBP from the Azure Retail Prices API, read on 10 December 2026.

## Goal

Nothing should keep running and costing money between sessions:
- **park** removes the charges that run by the hour;
- **resume** brings the app back;
- **automatic expiry** acts when a session is forgotten;
- **status** says what exists, what it has cost and when it expires.

[Decision 29](../adr/0029-terraform-and-powershell.md) applies throughout: Terraform defines every Azure resource, and PowerShell 7 does the rest (guards, running Terraform, jobs, checks and cleanup).

## What costs money while idle

In the demo profile ([`demo.tfvars`](../../infra/terraform/profiles/demo.tfvars)), one resource has a charge that runs by the hour whether or not anything is used:

| Resource | Tier | Charge while idle |
|---|---|---|
| API Management | Basic v2 | **£0.1567 an hour** ("Basic v2 Unit"): £3.76 a day, £0.94 for a 6-hour session |
| Container Apps | Consumption, `min_replicas = 0` | Billed by the second while a replica runs. With no traffic, none runs |
| Azure SQL | Free offer, serverless | Within the free monthly allowance; the database pauses when the allowance runs out ([SQL module](../../infra/terraform/modules/sql/main.tf)) |
| Cosmos DB | Free tier, capped at 1,000 RU/s | Within the free tier's 1,000 RU/s and 25 GB ([Cosmos module](../../infra/terraform/modules/cosmos/main.tf)) |
| AI Search, Document Intelligence | Free, F0 | None |
| Storage, Key Vault, Log Analytics | Standard | By use: £0.0146 a GB a month for hot blobs, £0.0229 for 10,000 vault operations, logs by the GB after a free allowance. Pennies for this workload |
| Foundry, Content Safety | Pay per use | By tokens and checks only |

**API Management is what a forgotten session costs.** At its list price it reaches the £20 hard stop after about 128 hours, a little over five days, and costs £114.39 in a 730-hour month: the whole £115 monthly cap on its own.

## Park and resume

### The options

- **P1, full teardown.** Park is today's teardown: `teardown.ps1`, then `teardown.ps1 -Apply`, then `leftovers.ps1`. Only the Terraform state storage is kept. Resume is the runbook from the plan before the apply (`deploy.ps1`, then `deploy.ps1 -Apply`) to the last check.
- **P2, a `parked` Terraform variable.** With `parked = true`, the plan removes API Management and keeps everything else, data included. Resume is an apply with `parked = false`. While parked, the app can't answer: every call goes through the gateway. If [event-driven ingestion](event-driven-ingestion.md#cost) is built, `parked = true` also removes the indexer's event-driven and scheduled jobs and the event subscription, so that nothing polls or runs while parked.

### Coming back, not only staying idle

P1 loses the search index and the database, so every resume runs the migrator and the indexer again. P2 keeps both.

| | P1, full teardown | P2, `parked` variable |
|---|---|---|
| Idle cost | The state storage: pennies a month | The state storage, plus the data stores' use-based charges: pennies a month. No hourly charge |
| Time to come back | About 1½ to 2½ hours, the runbook's estimate for a session without the evaluation: the apply alone is 25 to 45 minutes, and `session.ps1` 10 to 20. Not yet measured on Azure | One apply that creates API Management and what depends on it. The creation time of a Basic v2 service isn't stated on the pages read, so this is not estimated |
| API Management cost before the first question | Charged from the apply: about £0.07 to £0.12 for the apply, and up to £0.05 more for `session.ps1` | Charged from the apply that brings it back |
| Migrator and indexer on resume | Both run again. The migrator creates the tables, views and rows. The indexer extracts every document again, because the hashes it compares against were in the deleted index ([`IndexingUseCase`](../../src/Application/Knowledge/IndexingUseCase.cs)) | Neither needs to run. The indexer would find every document unchanged |
| Document Intelligence pages for each resume, today | 7 of the free tier's 500 a month: 4 PDF pages (2 + 1 + 1) and 3 Word files, each under 3,000 characters, so 1 page each. Markdown is read in code and uses none ([`AzureDocumentExtractor`](../../src/Infrastructure/Documents/AzureDocumentExtractor.cs)). That allows about 70 resumes a month | None |
| Document Intelligence pages for each resume, with corpus v2 | Every page of corpus v2, at every resume. The free tier analyses only the first 2 pages of each request, so corpus v2 needs S0: £7.6251 for 1,000 layout pages. A 1,000-page corpus would cost about £7.63 a resume, more than a whole session's budget | None, unless documents change |
| What is lost | Conversations and token counts in Cosmos DB, the database, the index, the role assignments and the managed identities, which the runbook then sets up again | Nothing but API Management, whose policy and backends Terraform recreates |

**Corpus v2 likely decides it.** With today's ten documents, P1 costs little to come back from. With a corpus of hundreds of pages on S0, every P1 resume costs as much as a session. Three ways round that:
- P2 keeps the index between sessions.
- P1 with an extraction cache that keeps the extracted text outside the workload, so a resume skips Document Intelligence. The cache would be a storage account that outlives the teardown, which is a second kept resource beside the state storage.
- P1 with the PDFs extracted in code, as the local profile does. See below.

**Extracting in code in Azure: supported today, not yet chosen.**
- **The code allows it.** The extractor is a setting, `Documents:Extractor`, either `Local` or `DocumentIntelligence` ([`DocumentOptions`](../../src/Infrastructure/Documents/DocumentOptions.cs)). The indexer uses the in-code extractor unless the setting is `DocumentIntelligence` with an endpoint ([`KnowledgeRegistration`](../../src/Infrastructure/Knowledge/KnowledgeRegistration.cs)). Only Terraform picks Document Intelligence: `Documents__Extractor = "DocumentIntelligence"` on the indexer job in [`apps.tf`](../../infra/terraform/apps.tf). So the change would be one Terraform setting. It has not run on Azure.
- **It costs no pages.** Extraction runs inside the indexer job, which Container Apps bills by the second.
- **What would be lost.** The in-code PDF reader ([`PdfReader`](../../src/Infrastructure/Documents/PdfReader.cs)) uses PdfPig for text and Tabula for tables:
  - it reads one column of text, so pages set in two columns, as many journal articles are, may come out with their lines interleaved;
  - it finds a table only when the table is a ruled grid, with more than one row and one column. A table without ruling lines is read as paragraphs;
  - it has no text recognition, so a scanned page with no text layer gives no text at all;
  - it has no step to drop page headers, footers and page numbers, which the Document Intelligence extractor drops ([`AzureDocumentExtractor`](../../src/Infrastructure/Documents/AzureDocumentExtractor.cs), `IsPageFurniture`).
- **Word and Markdown lose nothing that matters here.** The Word reader reads tables too ([`WordReader`](../../src/Infrastructure/Documents/WordReader.cs)), and Markdown is read in code by both extractors.
- [Tests](../../tests/UnitTests/LocalDocumentExtractorTests.cs) check that the in-code extractor finds headings, text and whole tables in the sample documents. Whether it is good enough for corpus v2 depends on that corpus's layouts, which its own plan would measure.

The page counts for corpus v2 come with its own plan. The Document Intelligence counting rules above come from its [service limits page](https://learn.microsoft.com/en-us/azure/ai-services/document-intelligence/service-limits) (section "Billing", in the page's version 3.1 text) and the free tier's 500 pages from its pricing page. Whether the same counting applies to the 4.0 API this code uses is not verified.

### What a teardown leaves behind

Several kinds of resource keep their name after deletion. While a name is kept, a new deploy can't use it unless the resource is recovered or purged.

| Resource | Kept after deletion | What [`versions.tf`](../../infra/terraform/versions.tf) does | Source |
|---|---|---|---|
| Key Vault | 90 days, with purge protection, so it can't be purged early | Handled. Not purged on destroy, and recovered by the next deploy (`recover_soft_deleted_key_vaults = true`) | [Key Vault soft delete](https://learn.microsoft.com/en-us/azure/key-vault/general/soft-delete-overview): "You can't reuse the name of a key vault that was soft-deleted, until the retention period expires" |
| API Management | 48 hours | Handled. Purged on destroy, and one found soft-deleted is recovered (`purge_soft_delete_on_destroy`, `recover_soft_deleted`) | [API Management soft delete](https://learn.microsoft.com/en-us/azure/api-management/soft-delete) |
| Foundry, Content Safety and Document Intelligence accounts | 48 hours | Handled. Purged on destroy (`cognitive_account`, `purge_soft_delete_on_destroy = true`) | [Recover or purge deleted Foundry resources](https://learn.microsoft.com/en-us/azure/ai-services/recover-purge-resources): "you can't create another one with the same name for 48 hours" |
| Log Analytics workspace | 14 days, with its name reserved | Handled. Deleted for good on destroy (`permanently_delete_on_destroy = true`) | [Delete a workspace](https://learn.microsoft.com/en-us/azure/azure-monitor/logs/delete-workspace) |
| Storage account | Recoverable for 14 days | Not handled, and not needed if the name is free: recovery requires that "a new storage account with the same name has not been created". That implies a new account can take the name, but it hasn't been tested | [Recover a deleted storage account](https://learn.microsoft.com/en-us/azure/storage/common/storage-account-recover) |
| SQL server | [`leftovers.ps1`](../../infra/deploy/leftovers.ps1) reports it as recoverable for 7 days | Not handled. Microsoft's backups page says instead that "You can't restore a deleted server". Which is right, and whether the name is kept, is not verified | [Recovery using backups](https://learn.microsoft.com/en-us/azure/azure-sql/database/recovery-using-backups), section "Restore deleted database" |

Those `versions.tf` settings are of two kinds:
- **Purge and permanent delete** (`purge_soft_delete_on_destroy`, `permanently_delete_on_destroy`) act only when Terraform destroys a resource.
- **Recovery** (`recover_soft_deleted_key_vaults`, `recover_soft_deleted`) acts later, when an apply creates a Key Vault or API Management service whose name a soft-deleted one holds.

A resource group deleted any other way skips the purges. The three AI services accounts then hold their names for 48 hours, the workspace for 14 days, and Key Vault and API Management until the next apply recovers them. Whether the storage account and the SQL server hold their names is not verified, as their rows say. This matters for expiry option E2 below.

### Budget guard on resume

Resume would refuse to start when the session's spend so far, plus the estimate for the session, would pass £20, or the month's spend would pass £115. It needs a floor from the clock, because Cost Management lags by hours.

The floor that [`cost.ps1`](../../infra/deploy/cost.ps1) works out today can't be used as it is. It counts every hour since `-AppliedAt`, so under P2 it would count parked hours, when API Management doesn't exist. Six hours deployed and then a week parked would show over £27 instead of about £0.94, and resume would refuse at the £20 limit. The floor would instead add up the intervals in which API Management existed:
- each apply that creates API Management opens an interval, and each park, by script or by E5, closes it;
- the intervals would be kept with the Terraform state storage, which outlives a park, so spend from before a park still counts after a resume;
- an E5 park is closed at the time its runbook job deleted the service.

Whether a soft-deleted service is billed during its 48 hours is not verified, as E5's standing cost row says. Until it is, the floor would count those 48 hours too.

## Automatic expiry

At the apply, Terraform would tag the resource group with the time the session expires, and put the same tag on the API Management service for E5. It would take that time from a variable that the deploy script works out, not from `timestamp()`, which would change at every plan. Something then has to act on the tag. This section compares five options and **doesn't recommend one yet**.

### The options

- **E1, a scheduled GitHub Actions workflow.** It signs in to Azure with OpenID Connect, through a federated credential that trusts one environment of this repository. On every attempt, retries included, it makes a fresh destroy plan against the remote state, and applies it only if planning succeeded. `teardown.ps1 -Apply` can't do that alone: it applies only the plans that an earlier run without `-Apply` saved on the same computer, and removes them after an apply attempt, so a fresh runner has none. The script would need a mode that plans, checks the plan as `-Apply` does today, and applies it in one run.
- **E2, an Azure Automation runbook.** It lives in a resource group of its own, outside the workload, and deletes the workload's resource group with a managed identity. That identity has a role on the workload resource group only, and none on the state storage. So it can't run a Terraform destroy, which needs the state.
- **E3, a scheduled Container Apps job inside the workload.** It runs the Terraform destroy from inside the environment it destroys.
- **E4, a scheduled task on the reader's computer.** It plans and applies a destroy as a session would, with a fresh plan on every attempt, in the same one-run mode as E1. A plan saved earlier may be gone, or out of date.
- **E5, an Azure Automation runbook that deletes only API Management,** the one resource with an hourly charge. It lives outside the workload, as in E2, and its managed identity has a role on that one service only. The workload's Terraform would make that role assignment, since the service is defined there. A role on the service doesn't reach the tags of its resource group, so E5 reads the expiry from the copy of the tag on the service itself. That keeps its role on the one service. The extend command changes both tags in the same apply. What E5 leaves is what a P2 park leaves, so coming back is P2's resume.

### The comparison

| | E1: GitHub Actions | E2: Automation runbook | E3: Container Apps job | E4: the reader's computer | E5: Automation runbook, API Management only |
|---|---|---|---|---|---|
| A credential that can delete resources lives outside Azure | No stored secret. But a workflow in this repository can get a token for an identity that can delete the workload and write the state. Whoever can change the workflow on `main`, or approve the environment, holds that power | No. A managed identity, scoped to the workload resource group | No. A managed identity, but it needs the state as well as the workload | Yes. The Azure CLI's sign-in on that computer, with the reader's own rights | No. A managed identity with a role on the API Management service only, where it also reads the expiry tag. It can't read the resource group's tags, or touch the data, the other resources or the state. It also can't purge the deleted service: purging needs `Microsoft.ApiManagement/locations/deletedservices/delete` at subscription scope ([API Management soft delete](https://learn.microsoft.com/en-us/azure/api-management/soft-delete), "Purge a soft-deleted instance") |
| Works with the computer off | Yes, with two limits. "In a public repository, scheduled workflows are automatically disabled when no repository activity has occurred in 60 days" ([disabling a workflow](https://docs.github.com/en/actions/managing-workflow-runs-and-deployments/managing-workflow-runs/disabling-and-enabling-a-workflow)). Scheduled runs "can be delayed during periods of high loads", and some "may be dropped" ([`schedule` event](https://docs.github.com/en/actions/writing-workflows/choosing-when-your-workflow-runs/events-that-trigger-workflows#schedule)). Neither page says what counts as activity, or that anyone is told when the workflow is disabled | Yes | Yes. Platform maintenance "might interrupt long-running job replicas" ([Container Apps jobs](https://learn.microsoft.com/en-us/azure/container-apps/jobs)) | No | Yes |
| Terraform state stays correct afterwards | Yes. It runs the Terraform destroy against the remote state | Recoverable. The state still lists the deleted resources. Terraform's next plan reads every object, finds them gone and proposes to create them again, and a refresh-only apply removes them from the state ([refresh tutorial](https://developer.hashicorp.com/terraform/tutorials/state/refresh), section "Run a refresh-only plan"). But the `versions.tf` purge settings don't run, so the three AI services accounts hold their names for 48 hours and the workspace for 14 days. Re-creating the workspace with the same name, group and region recovers it, according to the REST tab of [Delete a workspace](https://learn.microsoft.com/en-us/azure/azure-monitor/logs/delete-workspace), but whether Terraform's create does that is not verified | At risk. The destroy removes the job's own environment while it runs, so it may stop part-way and leave the state out of step | Yes. The same destroy as a session's | Recoverable. The next plan finds the service gone, with what Terraform defines under it, such as its APIs, policies and backends, and proposes to create them again ([refresh tutorial](https://developer.hashicorp.com/terraform/tutorials/state/refresh)). Within 48 hours, `recover_soft_deleted = true` in `versions.tf` makes that apply recover the soft-deleted service rather than be refused for its name. After 48 hours Azure deletes it, and the name is free. The purge on destroy doesn't run, because this isn't a Terraform destroy. Not verified: whether a recovered service comes back with its APIs and policies, which the soft-delete page doesn't say. If it does, Terraform's creates of those parts may fail as already existing. Also not verified: whether role assignments scoped to the deleted service go with it |
| A fork of this public repository could trigger it | No, by the sources read. "When a public repository is forked, scheduled workflows are disabled by default", and scheduled workflows run only on the default branch. A fork's token names the fork as its repository ([OIDC reference](https://docs.github.com/en/actions/reference/security/oidc)), so it doesn't match a credential that names this repository, and secrets "are not passed to the runner when a workflow is triggered from a forked repository". Not verified: whether a pull request from a fork can ask for a token at all. An environment that only `main` may deploy to closes that either way | No | No | No | No |
| Tenant or subscription ids in the repository or workflow logs | Only as encrypted secrets, which are redacted from logs. Configuration variables aren't stated to be masked, so they can't hold ids. The teardown already hides ids in what it prints. Whether the sign-in action prints any id is not verified | None in GitHub | None in GitHub | None. `tenant.local.json` stays git-ignored | None in GitHub |
| Tells someone before and after it acts | After: GitHub sends notices of completed or failed runs to whoever created a scheduled workflow, if their settings allow ([notifications for workflow runs](https://docs.github.com/en/actions/monitoring-and-troubleshooting-workflows/monitoring-workflows/notifications-for-workflow-runs)). Before: only if an earlier run opens an issue as a warning, which is not designed yet | Not by itself. An alert on the runbook's jobs, or an email from the runbook, would have to be built | Not by itself, and its logs go to the workspace that the destroy deletes | Only on that computer's screen, while someone is there | Not by itself, as E2 |
| What happens if it fails | A failed run sends a notice, and the next scheduled run tries again. If the workflow has been disabled for inactivity, nothing runs and no one is told: resume would have to refuse to deploy while the workflow is disabled | The job's status shows the failure in Automation. Retrying needs another schedule | The environment may be half destroyed, with its logs gone. The worst case of the five | Silent while the computer is off. If the Azure CLI's sign-in has expired, the task fails and only the computer records it | The job's status shows the failure in Automation. Nothing else is affected: only the hourly charge carries on, at £0.1567 an hour |
| Standing cost | None. Standard GitHub-hosted runners are free for public repositories ([Actions billing](https://docs.github.com/en/billing/managing-billing-for-your-products/managing-billing-for-github-actions/about-billing-for-github-actions)) | "Basic Runtime": 500 minutes a month at £0, then £0.0015 a minute. The pricing page's FAQ says the free units aren't available on rate plans with a fixed monthly credit, which may include a Visual Studio subscription. A few minutes a session costs pennies either way | Consumption by the second, for a few minutes a session. Not priced | None | As E2, for one deletion. The rest of the workload stays deployed, at pennies a month. Whether a soft-deleted service is billed during its 48 hours isn't stated on the soft-delete page, and `leftovers.ps1` treats it as possibly billed |

The subscription's spending limit stays the last backstop, but it isn't an expiry. Budget alerts can't be one either, because cost data arrives hours late.

All five would keep the scripts' guards: act only after the expiry time, refuse any tenant or subscription but the pinned one, and never touch the state storage. The OIDC subject format depends on when the repository was created ([OIDC reference](https://docs.github.com/en/actions/reference/security/oidc), "Immutable subject claims"). E1 would read the real subject before the federated credential is made.

### Extending an expiry during a session

The runbook's limits stay: the teardown starts **no more than 6 hours after the apply, and never after 22:00** ([runbook](../azure-runbook.md)).
- The deploy script would set the first expiry inside those limits.
- An extend command would apply a new expiry tag through Terraform, as an apply that changes only that tag. It would refuse a time past either limit, or one at which API Management's hours, added to the spend so far, would pass £20.
- The time would be stored in UTC, worked out from the reader's local 22:00, so that a runner on UTC reads the same moment.

## Status command

A read-only `status.ps1` would show:
- whether the workload exists, and whether it is parked;
- the time of the apply and the hours since;
- the cost floor from `cost.ps1`, and Cost Management's total;
- the expiry time and the time left;
- whether the expiry is armed: the workflow enabled (E1), the schedule present (E2, E3, E5), or the task registered (E4);
- any soft-deleted resource that holds a name the next deploy needs, as `leftovers.ps1` finds them.

It would check the tenant and subscription first, as every script does, and hide ids and names in what it prints.

## Risks

- **An expiry that fires during a session.** The extend command, and a warning before the expiry, reduce it.
- **An expiry that fails silently.** It is the worst case, because the purpose is to catch a session no one is watching. Each option's answer is in the comparison above.
- **State that no longer matches Azure,** after E2, E5 or a part-way E3. The next plan shows it, but a reader has to understand it.
- **Data stores left deployed with public endpoints, under P2 or after E5.** Between sessions the database, Cosmos DB, AI Search, storage and Key Vault stay up, with the demo profile's public endpoints, and the web app and the API keep their public ingress. What still protects them is what protects them during a session: keys and local sign-in are off everywhere, so every caller needs an Entra ID identity with a role. Azure SQL's firewall still lets in any Azure service, in any tenant ([security page, network exposure](../security.md#network-exposure-in-the-demo-profile)). The documents and seeded rows are synthetic ([`samples`](../../samples)), but not everything kept is:
  - Cosmos DB keeps each user's questions and answers with their Entra object id ([`CosmosConversationMemory`](../../src/Infrastructure/Memory/CosmosConversationMemory.cs), with the id from [`ChatUsers`](../../src/ApiService/ChatUsers.cs)) for 24 hours, and token counts by user id for 48 hours ([Cosmos module](../../infra/terraform/modules/cosmos/main.tf));
  - the audit log writes the user's id with each tool call to Log Analytics ([`LoggingAuditLog`](../../src/Infrastructure/Audit/LoggingAuditLog.cs)), kept for 30 days by the [monitoring module](../../infra/terraform/modules/monitoring/main.tf)'s default.

  Under P2 or after E5, all of it stays deployed between sessions, for days rather than hours. Private networking is [issue 58](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/58).
- **A resume that starts a second copy,** or one that starts after the £20 stop. The budget guard and the status command check both.
- **Names held after deletion,** blocking the next deploy. The preflight already checks the AI services accounts and API Management.

## Tests that would prove it

- **Offline script tests,** in the pattern of [`Test-SessionScripts.ps1`](../../infra/deploy/tests/Test-SessionScripts.ps1), with stand-ins for the Azure CLI:
  - park, resume, extend and status refuse the wrong tenant or subscription;
  - resume refuses when the spend so far plus the estimate would pass £20 or the month's £115;
  - the floor counts only the hours API Management existed: six hours deployed and then a week parked gives about £0.94, and spend from before a park still counts after a resume;
  - for E1 and E4, every attempt, retries included, makes a fresh destroy plan, and nothing is applied when planning fails;
  - extend refuses a time past 6 hours after the apply or past 22:00;
  - status gives the right answer with nothing deployed, deployed, parked and expired;
  - the expiry acts only after its time;
  - for E1, resume refuses while the expiry workflow is disabled.
- **A Terraform test** with a mocked provider, beside [`branding.tftest.hcl`](../../infra/terraform/tests/branding.tftest.hcl): with `parked = true` nothing billed by the hour is planned, with the default the demo profile's plan is unchanged, and the expiry tag is on both the resource group and the API Management service.
- **In a session:** park, read the idle cost with `status.ps1` the next day, resume, and ask one documents question and one data question. For the chosen expiry option, set an expiry a few minutes ahead, leave it, and check with `leftovers.ps1` that nothing is left. For E5, check instead that only API Management is gone, that the next plan creates only it and what Terraform defines under it, and that the apply succeeds within 48 hours of the deletion, while the soft-deleted service is recovered. That settles the two points marked not verified in E5's column.
