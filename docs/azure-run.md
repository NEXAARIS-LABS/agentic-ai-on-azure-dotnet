# Running on Azure

No session has yet got past the deploy. The first, on 16 December 2026, stopped during the apply: see [below](#first-session-16-december-2026-stopped-during-the-apply). This page holds the evidence from each session on Azure: what was deployed, what it cost according to Cost Management, and the result of each check. Every id, domain and name is hidden. The steps are in the README's [Deploy to Azure](../README.md#deploy-to-azure) section.

## Rehearsal: runbook steps 1 to 9, 9 December 2026

These steps create nothing billed by the hour. The only thing they leave in Azure is the Terraform state storage, kept for the session. The maintainer ran them. All passed, and the scripts hid every id, domain and name in their output.

| Step | Result | Time |
|---|---|---|
| 1. The test clients' secrets | Passed | Not recorded |
| 2. The images | Published from commit `f811c50`. All six pull without credentials, and an inspection found no secrets, tenant ids or client ids in them | Not recorded |
| 3 to 5. Sign in, select and pin the subscription | Passed | Not recorded |
| 6. The variables | Passed | Not recorded |
| 7. The preflight | PASS for every check | Not recorded |
| 8. The state storage | Created | Not recorded |
| 9. The plan | 80 to create, 0 to change, 0 to replace, 0 to delete | About as long as the 3 to 5 minutes estimated. Not timed exactly |

**Found in the rehearsal, and fixed:**
- **The plan's ending:** a plan ended with "Deploy finished", the cost warning and the teardown commands, although nothing had been deployed. It now ends with "Plan finished". Only an apply prints "Deploy finished", the warning and the teardown commands.
- **Terraform's separator line** was garbled in a Windows console. PowerShell read Terraform's UTF-8 output in the console's older code page. The scripts now read Terraform's output as UTF-8.
- **The storage account's network setting:** it used `public_network_access_enabled`, which azurerm 5.x deprecates for storage accounts, and now uses `public_network_access`.

## First session, 16 December 2026: stopped during the apply

The maintainer ran the session. Azure refused the SQL server in UK South four minutes into the apply, and the apply stopped there. Everything was torn down the same day, and `leftovers.ps1` found nothing of the workload left. Times are UK time, which in December is UTC.

| Step | Result | Time |
|---|---|---|
| The preflight | PASS for every check | 14:23 |
| The plan | Saved: 80 to create, 0 to change, 0 to replace, 0 to delete | 14:25 |
| The apply | Stopped. Azure refused the SQL server with `ProvisioningDisabled: Subscriptions are restricted from provisioning in this region`. Which resources the apply had created by then is not recorded | Started about 14:28, stopped 14:32 |
| The first teardown | Failed at the end: the resource group was not deleted, because "the Resource Group still contains Resources" | Start not recorded. Ended about 16:10 |
| The two resources Azure had added | Deleted with `az resource delete`, by their ids, after the group was listed and they were confirmed to be the only two things in it | 16:13 |
| A fresh destroy plan, then its apply | Applied. Deleting the resource group took 1 min 26 s | 16:15 to 16:20 |
| `leftovers.ps1` | Clean | 16:20 |

**Cost:** not yet read from Cost Management, which was throttling queries after the teardown. By the clock alone, at most £0.29: the hours from the apply to the cost check at API Management's hourly rate, as if it had existed the whole time.

None of the rows under [Must confirm on Azure](#must-confirm-on-azure) is settled by this session: it stopped during the apply, and which resources it created is not recorded.

### Why the SQL server was refused

The restriction is on the subscription in those regions, not on anything in the deployment. After the session, the SQL capabilities API (`Microsoft.Sql/locations/<region>/capabilities`, API version 2023-08-01) gave this for the subscription:

| Region | `status` | `reason` |
|---|---|---|
| UK South, UK West | Visible | "Subscriptions are restricted from provisioning in this region. Please choose a different region. For exceptions to this rule please open a support request with Issue type of 'Service and subscription limits'. …" |
| North Europe, West Europe | Visible | Begins "Provisioning is restricted in this region. …" |
| Sweden Central | Available | None |

A restricted region shows as Visible with a reason, not as Disabled. The preflight passed because it checks only that each resource provider lists UK South for its resource type, and that list doesn't show this restriction. It doesn't check whether this subscription may create one there.

### Why the first teardown failed

When Application Insights is created, Azure adds two resources to its resource group: a smart detector alert rule named "Failure Anomalies - " followed by the Application Insights name, and an action group named "Application Insights Smart Detection". Terraform didn't create them, so they aren't in its state, and the destroy plan doesn't delete them. The azurerm provider refuses to delete a resource group that still holds resources (its `prevent_deletion_if_contains_resources` setting, on by default), so the destroy deleted everything else and stopped at the group.

The order that worked was to delete both resources first, then make a fresh destroy plan and apply it. A fresh plan is needed in any case: `teardown.ps1` deletes the saved plan after applying it, whether or not the apply succeeded.

### Fixed since the session

- **Hiding ids** ([pull request 94](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/pull/94)). Terraform shortens a long id in its progress lines, such as `Still destroying... [id=...]`, to its first 39 characters, then `...`, then its last 38. A subscription id cut part-way through wasn't recognised as an id, so its first part was shown on the screen. The scripts now hide the whole id in those lines, anything after `/subscriptions/`, and any part of a GUID next to the `...`.
- **The test clients' secrets check** ([pull request 94](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/pull/94)). The runbook's command failed on Windows with "--output was unexpected at this time", because of the brackets in `--query "max([].endDateTime)"`, and the failed command showed an application id on the screen. The runbook now reads the JSON and sorts the dates in PowerShell, without `--query`. That command was run on Windows against Azure on 16 December 2026 and printed a date for each test client.
- **The doctor and a broken `tenant.local.json`** ([pull request 94](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/pull/94)). `doctor.ps1 -Entra` stopped with PowerShell's raw `ConvertFrom-Json` error, because `tenant.local.json` wasn't valid JSON: it had been overwritten by mistake before the session. The file was rebuilt from the signed-in Azure CLI after two checks: that the tenant matched the one the Entra ID setup used, and that the subscription held the Terraform state group from the rehearsal. The doctor now prints a FAIL that says the file isn't valid JSON, with the line and position, and goes on with its other checks. The deploy and Entra ID scripts stop with the same message. PowerShell's own error isn't shown, because it quotes the text around the mistake.
- **The teardown** ([pull request 98](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/pull/98)). The two resources Azure adds stopped the resource group from being deleted.
  - **The rule:** the provider's `disable_generated_rule` setting turns it off as soon as Azure has made it, and deletes it on destroy. Azure still makes it.
  - **The action group:** `teardown.ps1 -Apply` deletes "Application Insights Smart Detection" by that exact name, in the workload's resource group only, after the policy's destroy and before the workload's. Without `-Apply`, it only says whether the action group is there.
  - **The safety check:** the provider's check on the resource group stays on, so anything else left in the group still stops the destroy.
  - **After a failed destroy:** `teardown.ps1` now says that the saved plan has been deleted and a fresh plan is needed.
  - **Not yet tried on Azure:** see [Must confirm on Azure](#must-confirm-on-azure).
- **The region** ([pull request PRNUM](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/pull/PRNUM)). The deploy was limited to UK South, and the preflight didn't check whether the subscription may create an Azure SQL server there.
  - **The setting:** the region is `location` in the git-ignored `tenant.local.json`, `uksouth` if it names none. Every resource, the names, the location policy and the price estimates follow it.
  - **The check:** the preflight reads the SQL capabilities API and fails on anything but Available, before anything is created, with Azure's reason and the regions from a short list where the server can be created. It also checks the AI services SKUs, both models and that the longest name fits.
  - **Not yet tried on Azure:** see [Must confirm on Azure](#must-confirm-on-azure).

## Must confirm on Azure

The documentation and the offline tests can't settle these. Each is checked in the first session. If a check fails, the session stops there, and the next step is chosen from the error, as the last column says. No setting is loosened to get past it.

| What to confirm | How it shows | If it fails |
|---|---|---|
| AI Search on the Free tier accepts keys turned off (`local_authentication_enabled = false`). Microsoft's page on roles for AI Search says roles work on every tier, Free included, but doesn't say whether Free can have its keys turned off. | The apply creates the search service without an error. | The Free tier can't run without keys. Don't turn keys on: anyone with a key could read the index without Entra ID. Tear down. The choice is then AI Search Basic (`search_sku = "basic"` in `profiles/demo.tfvars`, about £1.85 a day more), or not deploying. Record the error here. |
| The SQL server accepts the migrator's managed identity as its Entra administrator by object id. The REST API defines the administrator's sid as the object id. | The apply creates the server, and the migrator job signs in. | The error names the administrator setting or the sign-in. Tear down. There is no safe workaround, such as SQL logins: record the error in an issue. |
| Whether the first apply waits for Data API builder's first revision to be ready. It can't start until the migrator has run. | The apply finishes, or waits on that revision until it times out. | Run `session.ps1 -Step Migrate` in a second window, as the [runbook](azure-runbook.md#2-deploy) says. Record how long the apply waited. |
| The managed identities can get tokens for `https://ai.azure.com` for the gateway's models API. | A chat answer comes back through the gateway. | `verify.ps1` shows the status code. Don't give the apps a key for Foundry. Record the code here, and tear down. |
| The token metric's dimensions are recorded. They need custom metrics with dimensions turned on in Application Insights, which Terraform has no setting for. | The metric shows a value for each caller. | Record it as not working. Leave the portal setting as it is, so that the deployment stays what Terraform made. |
| An empty environment variable (`Embedding__DocumentPrefix`) overrides the Ollama prefix in `appsettings.json`. | A search for a document's own words finds it, and the job's settings show the variable as empty. | Don't run the evaluation: an embedding with the wrong prefix makes every search worse, so its results would mislead. Record it, and tear down. |
| The web app's data-protection keys and token cache are lost when its replica stops, and nothing breaks, as [decision 27](adr/0027-deployment-and-region.md) expects. No key storage is configured, so ASP.NET Core keeps the keys inside the container. Also: whether an open page keeps the web app from scaling to zero. | The web app's first log lines say where the keys went: a folder that "may not be persisted outside of the container", or an "ephemeral key repository" in memory. People stay signed in while the replica runs. After it scales to zero and starts again, an open page shows "The connection to the server was lost", and a reload goes through sign-in again, usually without a prompt, to an empty chat. Record how long an idle page stayed connected. | Record what happened. A sign-in that fails with a correlation error, or that loops between the web app and Entra ID, means the key ring must be persisted first ([issue 70](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/70)): tear down. |
| The teardown empties the resource group. The provider turns the "Failure Anomalies" rule off and deletes it on destroy, and `teardown.ps1 -Apply` deletes the "Application Insights Smart Detection" action group while the rule, turned off, still refers to it. | `teardown.ps1 -Apply` prints "Deleted the action group…", then "Destroyed the workload configuration.", and the resource group is gone. | Open the resource group in the portal and record the type and name of each resource left. If they are only those two, delete them by hand, as on 16 December, then make a fresh destroy plan and apply it. Don't turn off the provider's check on the resource group. |
| A deployment in a region other than UK South, such as Sweden Central, creates every resource. The preflight's new checks (the SQL capabilities, the AI services SKUs and the regions' names) have run only against recorded and made-up answers, and the limits of a Container Apps environment's name and an AI Search service's name in a longer region are not known. | The preflight passes in the region, and the apply finishes. | A preflight line that fails or reads wrongly: run the command it stands for by hand and record the answer. A name Azure refuses for its length: tear down and record the limit. |
| The migrator keeps an Entra user who already exists in the database, instead of failing on it. | A second run of the migrator job succeeds. | The first run's users are already in place, so the session can go on. Record the error in an issue. |
| The web app signs in through its federated credential, with no client secret. | Sign-in in the browser succeeds after `setup.ps1 -Azure`. | Don't add a client secret. Check that `setup.ps1 -Azure` ran after the apply and printed "…now trusts the web managed identity…". Run it again, which adds only what is missing, wait five minutes and try again. If it still fails, record Entra ID's error code (`AADSTS…`) here. |
| `session.ps1` finds a failed job's log lines in `ContainerAppConsoleLogs` by the execution's name. The table's reference doesn't say which column names a job's replica. | A failed job shows its last lines, or `-LogsOnly` does a few minutes later. | Read the log in the portal instead: the job's **Execution history**, then its logs. Record which column held the name. |
| The gateway's own request is in the same trace as the API's, through W3C trace context. Microsoft's page on API Management and Application Insights says it logs a request for every incoming call, but not what role name it gives it, so `verify.ps1` counts any request in the trace that comes from none of the apps as the gateway's. | The trace check shows at least one gateway request. | Record the services the check found. Leave the gateway's diagnostic settings as Terraform made them. |
| The API's and the MCP server's managed identities get tokens that carry their app roles. | A data question is answered, from the API through the MCP server to Data API builder. | Don't loosen the role checks. If anything asked before `setup.ps1 -Azure` ran, the identities may hold a token without the role: see the [runbook](azure-runbook.md#3-entra-id-then-the-session). Otherwise record the error here. |

## Not checked directly on Azure

These are not verified on Azure, and the pages here don't claim they are.

| What | Status |
|---|---|
| Resuming a run from its checkpoint in Cosmos DB, and the lease that stops two requests resuming the same run at once | **Not checked directly on Azure.** `verify.ps1` can't start a run that stops part-way, so it doesn't resume one. They are exercised only through the cross-user attack in the evaluation, which tries to resume another user's run. That attack checks that another user's run gives nothing away. It doesn't show that a resume, or the lease, works for the run's own user |
| Private networking: virtual network, private endpoints and private DNS | **Not checked on Azure, and not built.** Only the demo profile is meant for Azure sessions, and it uses public endpoints with Entra ID required. The secure profile turns public network access off, but its private networking is documented, not built in Terraform, and never deployed. Building it is [issue 58](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/58), and deploying the design it proposes would cost about £28 a day, with Azure SQL awake at its minimum |
