# Runbook: one session on Azure

Every command for one session, in order: what you should see after each, and roughly how long it takes. Run them yourself, in one PowerShell 7 window at the root of the repository, on `main` after `git pull`. Nothing here prints a tenant id, a subscription id, a domain or a user name, so you can paste any output into the conversation.

> **Latest teardown start: 6 hours after you start step 9 (the apply), and never after 22:00.** For example, start step 9 at 10:00 and you start step 19 by 16:00; start step 9 at 17:00 and you start step 19 by 22:00.
> - **Why 6 hours:** that's the session the £7 estimate assumes, which is £0.94 of API Management.
> - **Why 22:00:** the teardown takes up to 40 minutes, plus the leftovers check and perhaps a second destroy, so starting by 22:00 still finishes the same day.
>
> If the evaluation isn't finished by then, tear down anyway and carry on another day.

**The marks:**
- **[Azure]** creates, changes or deletes something in Azure, including data such as documents, rows and chat turns.
- **[Entra]** creates, changes or deletes something in Entra ID.
- **[£]** costs money by itself.

Steps without a mark only read, or change nothing outside this computer. From step 9 until step 21, API Management is billed by the hour whatever you run, so every minute in between costs about £0.003.

> **Cost.** API Management Basic v2 costs about £3.76 a day (£0.157 an hour) from the apply until the teardown, with or without traffic. The rest is free tiers or pennies, apart from the evaluation, which is priced before each run. The approved budget is about £7 a session, with a hard stop at £20. Tear down the same day.

**The times are estimates.** None of these steps has run on Azure yet. The first session records the real times in [Running on Azure](azure-run.md). Without the evaluation, a session should take about 1½ to 2½ hours, which is £0.25 to £0.40 of API Management.

**If any step prints something you don't expect, stop there and paste its output.** Don't change a setting to get past it. A failed step leaves things as they are, and the teardown at the end removes everything.

## Before the day

| | Marks | Command | What you should see | Time |
|---|---|---|---|---|
| 1 | | Check the test clients' secrets, which last 30 days: see [below](#check-the-test-clients-secrets) | Two dates, both after the session | 1 min |
| 2 | | Run the **Images** workflow on `main` and make the six packages public: see the README's [Deploy to Azure](../README.md#deploy-to-azure), step 2 | A green run, whose summary says "Set TF_VAR_image_tag to" a commit | 10 min |

### Check the test clients' secrets

```powershell
$ids = @{}
dotnet user-secrets list --project src/AppHost |
    Select-String '^EntraTests:(\w+):ClientId = (.+)$' |
    ForEach-Object { $ids[$_.Matches[0].Groups[1].Value] = $_.Matches[0].Groups[2].Value.Trim() }
foreach ($client in $ids.Keys) { "$client expires " + (az ad app credential list --id $ids[$client] --query "max([].endDateTime)" --output tsv) }
```

You should see `DocumentsAndData expires …` and `DocumentsOnly expires …`. If either date is before the end of the session, renew them before deploying: `pwsh infra/entra/teardown.ps1`, then `pwsh infra/entra/setup.ps1`. **[Entra]** That deletes the app registrations and makes new ones with new client ids, which step 5 below then picks up.

Step 2 publishes packages to GitHub, not Azure, and costs nothing: Actions minutes are free for a public repository.

## 1. Sign in and check

| | Marks | Command | What you should see | Time |
|---|---|---|---|---|
| 3 | | `az login --tenant <your tenant id>` | The browser sign-in, then a list of subscriptions | 1 min |
| 4 | | `az account set --subscription "<the Visual Studio Enterprise subscription's name>"` | Nothing | – |
| 5 | | Set the variables: see [below](#the-variables) | Nothing. They last only as long as this window | 1 min |
| 6 | | `pwsh infra/deploy/preflight.ps1` | PASS for every check, and "Ready to deploy." Any FAIL: stop | 1–2 min |
| 7 | **[Azure] [£]** | `pwsh infra/deploy/bootstrap-state.ps1 -WhatIf`, then `pwsh infra/deploy/bootstrap-state.ps1`. Creates the state resource group and storage account, and gives you a role on it: pennies a month | "The tfstate container is ready." and "Wrote infra/terraform/backend.hcl." Kept from an earlier session, it says the state storage already exists | 2–3 min |

### The variables

```powershell
$env:TF_VAR_cost_center = "<cost centre tag>"
$env:TF_VAR_ops_team = "<operations team tag>"
$env:TF_VAR_image_tag = "<the commit from the Images workflow>"
$env:TF_VAR_evaluation_session = "true"
# The client ids that infra/entra/setup.ps1 saved in the AppHost's user-secrets. Nothing is printed.
$ids = @{}
dotnet user-secrets list --project src/AppHost |
    Select-String '^Parameters:entra-(web|api|mcp|dab)-client-id = (.+)$' |
    ForEach-Object { $ids[$_.Matches[0].Groups[1].Value] = $_.Matches[0].Groups[2].Value.Trim() }
$env:TF_VAR_entra_client_ids = $ids | ConvertTo-Json -Compress
```

`TF_VAR_evaluation_session` lets the two test clients ask, which `verify.ps1` and the evaluation need, and raises the limits for this session only. The deployment is torn down the same day, so it is never left on.

## 2. Deploy

| | Marks | Command | What you should see | Time |
|---|---|---|---|---|
| 8 | | `pwsh infra/deploy/deploy.ps1` | The plan, then "Saved the plan: *n* to create, 0 to change, 0 to replace, 0 to delete. Nothing has been changed yet." Anything to change, replace or delete on a first deploy: stop and paste it | 3–5 min |
| 9 | **[Azure] [£]** | `pwsh infra/deploy/deploy.ps1 -Apply`. Creates the whole workload. **API Management's hourly charge starts** | "Applied. Next, the policy", then "Deploy finished at" a time, the cost warning and the teardown commands. **Note the time: API Management's charge started at this apply** | 25–45 min |
| 10 | **[Azure]** | `pwsh infra/deploy/deploy.ps1 -Part policy`, then `pwsh infra/deploy/deploy.ps1 -Part policy -Apply` | "Saved the plan: … 0 to delete", then "Applied." | 2–3 min |

**If the apply stops.** It prints "The apply stopped part-way" and the teardown commands. Paste the output and stop. Two failures are already expected as possible:
- **AI Search refuses keys turned off on the Free tier.** Stop and tell me. Don't turn keys on.
- **The apply waits on Data API builder.** It can't start until the migrator has run. If the apply sits on the Data API builder app for more than 20 minutes, run **[Azure] [£]** `pwsh infra/deploy/session.ps1 -Step Migrate` in a second window with the same variables, and let the apply carry on. If the apply has already failed on it, run that command, then steps 8 and 9 again: the new plan should create only what is missing.

## 3. Entra ID, then the session

| | Marks | Command | What you should see | Time |
|---|---|---|---|---|
| 11 | | `pwsh infra/entra/setup.ps1 -Azure -WhatIf` | Four "What if" lines: the redirect URIs, the federated credential and the two app roles. Nothing changed | 1 min |
| 12 | **[Entra]** | **`pwsh infra/entra/setup.ps1 -Azure`** | "Added the deployed sign-in and sign-out addresses…", "…now trusts the web managed identity…", "Gave Tools.Call…", "Gave Data.Read…", then "Done." | 1 min |
| 13 | | Wait five minutes | – | 5 min |

> **Step 12 must run after the deploy (step 9) and before anyone opens the app, or runs anything against it.** Azure caches a managed identity's token for up to 24 hours. If the API or the MCP server fetches a token before step 12 has given it its app role, it keeps using that token without the role. The calls from the API to the MCP server, or from the MCP server to Data API builder, are then refused for up to a day.
>
> **If someone opens the app or runs a script against it too early:**
> - **Before the browser can sign in,** nothing is cached: sign-in fails until step 12, because the web app's address isn't a redirect URI yet. Just carry on.
> - **If a question did reach the API** (a test client, a script or the evaluation), run step 12, wait five minutes and run step 15. If "The MCP server reads Azure SQL through Data API builder" passes, carry on.
> - **If it fails with a refusal between the services,** restarting the apps doesn't help: the cache is in Azure, not in the app. Tear down (steps 19 to 23), deploy again from step 8, and run step 12 straight after the apply. New managed identities start with no cached token. That costs about an hour, and pennies of API Management.

| | Marks | Command | What you should see | Time |
|---|---|---|---|---|
| 14 | **[Azure] [£]** | `pwsh infra/deploy/session.ps1`. Runs two jobs, uploads the documents, fills the database and the search index: pennies of embedding tokens and Container Apps time | "The migrator job ended: Succeeded", "Uploaded 10 files from samples/documents.", "The indexer job ended: Succeeded", then "Ready." If storage refuses the upload at first, it tries again for up to 2½ minutes while your new role starts to work. A job that fails shows its last log lines, and the script stops | 10–20 min |
| 15 | **[Azure] [£]** | `pwsh infra/deploy/verify.ps1`. Four questions: a few thousand tokens and a few Content Safety checks, well under a penny. Writes chat turns and usage counts to Cosmos DB | PASS lines, then "17 checks: … 0 failed". The two telemetry checks may say WAIT. Any FAIL: stop and paste the output | 3–5 min |
| 16 | **[Azure] [£]** | Open the web app's address (the `addresses.web` Terraform output) in a browser, sign in, and ask one documents question and one data question | Two answers with sources | 5 min |
| 17 | | Five minutes later: `pwsh infra/deploy/verify.ps1 -Only Telemetry` | PASS for the token metric and the trace, and "the web app is in it" | 1 min |

To read the web app's address without printing anything else: `terraform -chdir=infra/terraform output -json addresses | ConvertFrom-Json | Select-Object -ExpandProperty web`. Treat it as private: it isn't secret, but it doesn't go in the repository or a log.

The rate-limit check in step 15 leaves the documents and data test client throttled for up to a minute. Wait a minute before the evaluation.

## 4. Policy evidence

| | Marks | Command | What you should see | Time |
|---|---|---|---|---|
| 18 | **[Azure]** | The compliance summary and one deny, below. The deny test tries to create a storage account, which the policy should refuse | Two counts, then `True` | 5 min |

```powershell
$rg = terraform -chdir=infra/terraform output -raw resource_group_name
az policy state summarize --resource-group $rg --query "results.{nonCompliantResources:nonCompliantResources, nonCompliantPolicies:nonCompliantPolicies}" --output json
# A storage account that breaks only the public blob access policy: it has every mandatory tag, a UK region and no
# shared keys, so no other policy refuses it. Prints True only if the refusal names that policy. The error itself holds
# ids, so it stays in $refusal and isn't printed.
$name = "stdeny$(Get-Random -Minimum 100000 -Maximum 999999)"
$refusal = az storage account create --name $name --resource-group $rg --location uksouth --sku Standard_LRS `
    --allow-blob-public-access true --allow-shared-key-access false `
    --tags app=agenticai env=demo criticality=low costcenter=demo opsteam=demo --only-show-errors 2>&1 | Out-String
$refusal -match 'RequestDisallowedByPolicy' -and $refusal -match '4fa4b6c0-31ca-4c0d-b10d-24b96f62a751|deny-public-blob-access'
```

`4fa4b6c0-31ca-4c0d-b10d-24b96f62a751` is the id of Azure's built-in policy "Storage account public access should be disallowed", the same for everyone, and `deny-public-blob-access` is its name in `infra/policy/main.tf`.

A new deployment's compliance can take up to 30 minutes to appear. If the counts are empty, run `az policy state trigger-scan --resource-group $rg` and try again later. If the deny test prints `False` instead of `True`, run `[bool](az storage account show --name $name --resource-group $rg --query name --output tsv 2>$null)`. If that prints `True`, the account was created: delete it at once with **[Azure]** `az storage account delete --name $name --resource-group $rg --yes`, so that it can't block the teardown. Either way, tell me, and don't print `$refusal`: it holds the subscription id.

## 5. The evaluation, on your go

**[£]** I run these one at a time, from this computer, against the gateway, and only when you say go. Before each run I give its estimate. I stop and ask if the spend so far, from your Cost Management, passes £10. The plan's order:
1. the default path on the golden sets and the harder set;
2. both attack sets. These need the attack documents and tickets. **[Azure] [£]** `pwsh infra/deploy/session.ps1 -Step Upload -Attacks`, and a deploy with `$env:TF_VAR_attack_data = "true"` (steps 8 and 9), then `session.ps1 -Step Migrate` and `session.ps1 -Step Index`. They change other questions' answers, so they come last;
3. the other paths on the harder set, if the cost so far allows.

## 6. Tear down, the same day

| | Marks | Command | What you should see | Time |
|---|---|---|---|---|
| 19 | **[Entra]** | `pwsh infra/entra/teardown.ps1 -Azure` | "Removed the deployed sign-in and sign-out addresses…", "Removed the federated credential…", and the two roles removed. The app registrations stay, for local use | 1 min |
| 20 | | `pwsh infra/deploy/teardown.ps1` | A destroy plan for the policy and one for the workload: "Saved the … destroy plan: *n* to delete." Check that nothing is to be created | 3–5 min |
| 21 | **[Azure]** | `pwsh infra/deploy/teardown.ps1 -Apply`. Deletes everything the deploy made | "Destroyed the policy configuration." and "Destroyed the workload configuration." **Note the time: API Management's charge stops here** | 20–40 min |
| 22 | | `pwsh infra/deploy/leftovers.ps1` | "None." under resources and policy objects. Under soft-deleted resources: the Key Vault, which purge protection keeps for 90 days at no cost, and perhaps the AI services accounts and API Management | 1–2 min |
| 23 | **[Azure]** | `pwsh infra/deploy/leftovers.ps1 -Purge`, then `pwsh infra/deploy/leftovers.ps1` again | "Purged by this run: …", then only the Key Vault under soft-deleted resources | 2–5 min |
| 24 | | Close the window, or `Remove-Item env:TF_VAR_*` | Nothing | – |

**If the destroy stops part-way,** it says so and prints the commands to make a new destroy plan and apply it. Run them, then step 22. Paste the output if it fails twice.

**What may be left, and what it costs:**
- **The state storage:** pennies a month. It keeps the state between sessions. To remove it: **[Azure]** `pwsh infra/deploy/bootstrap-state.ps1 -Remove`.
- **The Key Vault:** soft-deleted for 90 days and can't be purged. It costs nothing, and the next deploy recovers it.
- **The app registrations:** free, and kept for local use. **[Entra]** `pwsh infra/entra/teardown.ps1` removes them.

**The next day:** in the portal's Cost Management, filter by the tag `app = agenticai` and paste the total. Cost data lags by several hours, sometimes a day. It goes in [Running on Azure](azure-run.md) as the session's cost.
