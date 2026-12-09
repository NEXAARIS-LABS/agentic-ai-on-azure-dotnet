# Runbook: one session on Azure

Every command for one session, in order: what you should see after each, and roughly how long it takes. Run them yourself, in one PowerShell 7 window at the root of the repository, on `main` after `git pull`.

**Don't paste the output of step 3 (`az login`).** It lists your subscriptions with their ids, and shows your tenant and your user name. Apart from that step, nothing here prints a tenant id, a subscription id, a domain or a user name, so you can paste the output of any other step into the conversation.

> **Latest teardown start: 6 hours after you start step 10 (the apply), and never after 22:00.** For example, start step 10 at 10:00 and you start step 20 by 16:00; start step 10 at 17:00 and you start step 20 by 22:00.
> - **Why 6 hours:** that's the session the £7 estimate assumes, which is £0.94 of API Management.
> - **Why 22:00:** the teardown takes up to 40 minutes, plus the leftovers check and perhaps a second destroy, so starting by 22:00 still finishes the same day.
>
> If the evaluation isn't finished by then, tear down anyway and carry on another day.

**The marks:**
- **[Azure]** creates, changes or deletes something in Azure, including data such as documents, rows and chat turns.
- **[Entra]** creates, changes or deletes something in Entra ID.
- **[£]** costs money by itself.

Steps without a mark only read, or change nothing outside this computer. From step 10 until step 22, API Management is billed by the hour whatever you run, so every minute in between costs about £0.003.

> **Cost.** API Management Basic v2 costs about £3.76 a day (£0.157 an hour) from the apply until the teardown, with or without traffic. The rest is free tiers or pennies, apart from the evaluation, which is priced before each run. The approved budget is about £7 a session, with a hard stop at £20. Tear down the same day.

**The times are estimates.** None of these steps has run on Azure yet. The first session records the real times in [Running on Azure](azure-run.md). Without the evaluation, a session should take about 1½ to 2½ hours, which is £0.25 to £0.40 of API Management.

**If any step prints something you don't expect, stop there and paste its output.** Don't change a setting to get past it. A failed step leaves things as they are, and the teardown at the end removes everything.

## Before the day

| | Marks | Command | What you should see | Time |
|---|---|---|---|---|
| 1 | | Check the test clients' secrets, which last 30 days: see [below](#check-the-test-clients-secrets). The Azure CLI must be signed in, as in step 3 | Two dates, both after the session | 1 min |
| 2 | | Run the **Images** workflow on `main` and make the six packages public: see the README's [Deploy to Azure](../README.md#deploy-to-azure), step 2 | A green run, whose summary says "Set TF_VAR_image_tag to" a commit | 10 min |

### Check the test clients' secrets

```powershell
$ids = @{}
dotnet user-secrets list --project src/AppHost |
    Select-String '^EntraTests:(\w+):ClientId = (.+)$' |
    ForEach-Object { $ids[$_.Matches[0].Groups[1].Value] = $_.Matches[0].Groups[2].Value.Trim() }
foreach ($client in $ids.Keys) { "$client expires " + (az ad app credential list --id $ids[$client] --query "max([].endDateTime)" --output tsv) }
```

You should see `DocumentsAndData expires …` and `DocumentsOnly expires …`. If either date is before the end of the session, renew them before deploying: `pwsh infra/entra/teardown.ps1`, then `pwsh infra/entra/setup.ps1`. **[Entra]** That deletes the app registrations and makes new ones with new client ids, which step 6 below then picks up.

Step 2 publishes packages to GitHub, not Azure, and costs nothing: Actions minutes are free for a public repository.

## Rehearsal, on an earlier day

Steps 1 to 9 cost nothing, or pennies, so you can run them on an earlier day to check your tools, the sign-in and the plan. Nothing billed by the hour exists until step 10.
- **What they leave behind:** step 8 creates the state storage, which costs pennies a month. Keep it for the session; **[Azure]** `pwsh infra/deploy/bootstrap-state.ps1 -Remove` removes it. Step 9 only saves a plan, and changes nothing in the workload.
- **On the day itself:** start again at step 3, in a new window, set the variables (step 6) again, and **run step 9 again before step 10.** `deploy.ps1 -Apply` applies the last saved plan as it stands, with the image tag and settings it was made with.
- **If the rehearsal stops at a FAIL,** paste its output. Nothing billed has been created, so there is nothing to tear down apart from the state storage.

**The tools, and what checks them.** The preflight (step 7) checks every tool the session needs, and prints PASS or FAIL with the version it found and the version needed. It doesn't check Docker, because the session doesn't need it, and it says so.

| Tool | Version needed | What the preflight checks | Check it yourself |
|---|---|---|---|
| PowerShell | 7.2 or later | Every script, the preflight included, refuses to start on an older version | `pwsh --version` |
| Terraform | 1.17 or a later 1.x, as `required_version = "~> 1.17"` in the Terraform asks | Its version, and that it is installed | `terraform version` |
| Azure CLI | 2.85 or later: the version the Entra ID scripts ran with against a real tenant. Nothing older has been tried | Its version, and that it is installed and signed in to the pinned tenant and subscription | `az version` |
| .NET SDK | 10.0.404 or a later 10.0 SDK, as `global.json` asks. A newer major version, such as 11, doesn't count | Its version, and that it is installed. `dotnet user-secrets` needs it in steps 1 and 6, and so does `verify.ps1` | `dotnet --list-sdks` |
| Git | 2.0 or later. The session uses only `git pull` and `git check-ignore`, which every Git 2 has | Its version, and that it is installed | `git --version` |
| Docker | Not needed for the session. Terraform and the scripts run without it, and GitHub Actions builds the images | Nothing: it prints "Docker : not checked" with the reason | – |

## 1. Sign in and check

| | Marks | Command | What you should see | Time |
|---|---|---|---|---|
| 3 | | `az login --tenant (Get-Content infra/entra/tenant.local.json -Raw \| ConvertFrom-Json).tenantId`, which reads the tenant id from the file, so you don't type it | The browser sign-in, then a list of your subscriptions **with their ids: don't paste it**. If it asks you to pick a subscription, press Enter to change nothing: step 4 selects it | 1 min |
| 4 | | Select the subscription, and confirm it is the pinned one: see [below](#select-the-subscription) | The names of your subscriptions, then `Selected the pinned subscription: True` and `Signed in to the pinned tenant: True` | 1 min |
| 5 | | **The first session only:** pin the subscription in the git-ignored file: see [below](#pin-the-subscription-the-first-time-only). Later sessions skip it | `Pinned the CLI's default subscription.` and `Git ignores the file: True` | 1 min |
| 6 | | Set the variables: see [below](#the-variables) | Nothing. They last only as long as this window | 1 min |
| 7 | | `pwsh infra/deploy/preflight.ps1` | PASS for every check, and "Ready to deploy." Any FAIL: stop | 1–2 min |
| 8 | **[Azure] [£]** | `pwsh infra/deploy/bootstrap-state.ps1 -WhatIf`, then `pwsh infra/deploy/bootstrap-state.ps1`. Creates the state resource group and storage account, and gives you a role on it: pennies a month | "The tfstate container is ready." and "Wrote infra/terraform/backend.hcl." Kept from an earlier session, it says the state storage already exists | 2–3 min |

### Select the subscription

**Subscription names can look alike.** For example, "Visual Studio Enterprise" and "Visual Studio Enterprise Subscription", two Visual Studio subscriptions from different benefits, or the same name in two directories. Selecting by name can pick the wrong one. List the names, without their ids, and select the one you mean:

```powershell
az account list --query "[].{name:name, state:state, default:isDefault}" --output table
az account set --subscription "<the Visual Studio Enterprise subscription's name>"
```

Then confirm that the CLI's selected subscription is the pinned one. This compares the ids and prints only `True` or `False`:

```powershell
$pins = Get-Content infra/entra/tenant.local.json -Raw | ConvertFrom-Json
$account = az account show --output json | ConvertFrom-Json
"Selected the pinned subscription: $($account.id -eq $pins.subscriptionId)"
"Signed in to the pinned tenant: $($account.tenantId -eq $pins.tenantId)"
```

- **On the first session,** the first line says `False`, because nothing is pinned yet. Make sure you selected the right name, then do step 5, which ends with this check.
- **If it says `False` on a later session,** two subscriptions may share the name. Select the pinned one by its id, read straight from the file so that the id is never shown: `az account set --subscription $pins.subscriptionId`. Then run the check again. If it still says `False`, stop and tell me.

The preflight (step 7) makes the same comparison and refuses to go on if they differ.

### Pin the subscription, the first time only

The deploy scripts change only the subscription named in `infra/entra/tenant.local.json`. Git ignores that file, so the ids in it are never committed. It holds two ids, in this format:

```json
{
  "tenantId": "<your tenant id>",
  "subscriptionId": "<the Visual Studio Enterprise subscription's id>"
}
```

`tenantId` is already there from the Entra ID setup. This writes `subscriptionId` from the CLI's selected subscription, which step 4 chose, and keeps the rest of the file. It writes nothing if the CLI is signed in to another tenant, and it prints no id:

```powershell
$path = 'infra/entra/tenant.local.json'
$pins = Get-Content $path -Raw | ConvertFrom-Json -AsHashtable
$account = az account show --output json | ConvertFrom-Json
if ($account.tenantId -ne $pins.tenantId) { 'The CLI is signed in to another tenant. Nothing was written: stop.' }
else {
    $pins.subscriptionId = $account.id
    $pins | ConvertTo-Json | Set-Content $path
    "Pinned the CLI's default subscription."
}
git check-ignore --quiet $path; "Git ignores the file: $($LASTEXITCODE -eq 0)"
```

Then run the check in [step 4](#select-the-subscription) again: both lines should say `True`. If `Git ignores the file` says `False`, stop and tell me before anything else: the file must never be committed.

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
| 9 | | `pwsh infra/deploy/deploy.ps1` | The plan, then "Saved the plan: *n* to create, 0 to change, 0 to replace, 0 to delete. Nothing has been changed yet." Anything to change, replace or delete on a first deploy: stop and paste it | 3–5 min |
| 10 | **[Azure] [£]** | `pwsh infra/deploy/deploy.ps1 -Apply`. Creates the whole workload. **API Management's hourly charge starts** | "Applied. Next, the policy", then "Deploy finished at" a time, the cost warning and the teardown commands. **Note the time: API Management's charge started at this apply** | 25–45 min |
| 11 | **[Azure]** | `pwsh infra/deploy/deploy.ps1 -Part policy`, then `pwsh infra/deploy/deploy.ps1 -Part policy -Apply` | "Saved the plan: … 0 to delete", then "Applied." | 2–3 min |

**If the apply stops.** It prints "The apply stopped part-way" and the teardown commands. Paste the output and stop. Two failures are already expected as possible:
- **AI Search refuses keys turned off on the Free tier.** Stop and tell me. Don't turn keys on.
- **The apply waits on Data API builder.** It can't start until the migrator has run. If the apply sits on the Data API builder app for more than 20 minutes, run **[Azure] [£]** `pwsh infra/deploy/session.ps1 -Step Migrate` in a second window with the same variables, and let the apply carry on. If the apply has already failed on it, run that command, then steps 9 and 10 again: the new plan should create only what is missing.

## 3. Entra ID, then the session

| | Marks | Command | What you should see | Time |
|---|---|---|---|---|
| 12 | | `pwsh infra/entra/setup.ps1 -Azure -WhatIf` | Four "What if" lines: the redirect URIs, the federated credential and the two app roles. Nothing changed | 1 min |
| 13 | **[Entra]** | **`pwsh infra/entra/setup.ps1 -Azure`** | "Added the deployed sign-in and sign-out addresses…", "…now trusts the web managed identity…", "Gave Tools.Call…", "Gave Data.Read…", then "Done." | 1 min |
| 14 | | Wait five minutes | – | 5 min |

> **Step 13 must run after the deploy (step 10) and before anyone opens the app, or runs anything against it.** Azure caches a managed identity's token for up to 24 hours. If the API or the MCP server fetches a token before step 13 has given it its app role, it keeps using that token without the role. The calls from the API to the MCP server, or from the MCP server to Data API builder, are then refused for up to a day.
>
> **If someone opens the app or runs a script against it too early:**
> - **Before the browser can sign in,** nothing is cached: sign-in fails until step 13, because the web app's address isn't a redirect URI yet. Just carry on.
> - **If a question did reach the API** (a test client, a script or the evaluation), run step 13, wait five minutes and run step 16. If "The MCP server reads Azure SQL through Data API builder" passes, carry on.
> - **If it fails with a refusal between the services,** restarting the apps doesn't help: the cache is in Azure, not in the app. Tear down (steps 20 to 24), deploy again from step 9, and run step 13 straight after the apply. New managed identities start with no cached token. That costs about an hour, and pennies of API Management.

| | Marks | Command | What you should see | Time |
|---|---|---|---|---|
| 15 | **[Azure] [£]** | `pwsh infra/deploy/session.ps1`. Runs two jobs, uploads the documents, fills the database and the search index: pennies of embedding tokens and Container Apps time | "The migrator job ended: Succeeded", "Uploaded 10 files from samples/documents.", "The indexer job ended: Succeeded", then "Ready." If storage refuses the upload at first, it tries again for up to 2½ minutes while your new role starts to work. A job that fails shows its last log lines, and the script stops | 10–20 min |
| 16 | **[Azure] [£]** | `pwsh infra/deploy/verify.ps1`. Four questions: a few thousand tokens and a few Content Safety checks, well under a penny. Writes chat turns and usage counts to Cosmos DB | PASS lines, then "17 checks: … 0 failed". The two telemetry checks may say WAIT. Any FAIL: stop and paste the output | 3–5 min |
| 17 | **[Azure] [£]** | Open the web app's address (the `addresses.web` Terraform output) in a browser, sign in, and ask one documents question and one data question | Two answers with sources | 5 min |
| 18 | | Five minutes later: `pwsh infra/deploy/verify.ps1 -Only Telemetry` | PASS for the token metric and the trace, and "the web app is in it" | 1 min |

To read the web app's address without printing anything else: `terraform -chdir=infra/terraform output -json addresses | ConvertFrom-Json | Select-Object -ExpandProperty web`. Treat it as private: it isn't secret, but it doesn't go in the repository or a log.

The rate-limit check in step 16 leaves the documents and data test client throttled for up to a minute. Wait a minute before the evaluation.

## 4. Policy evidence

| | Marks | Command | What you should see | Time |
|---|---|---|---|---|
| 19 | **[Azure]** | The compliance summary and one deny, below. The deny test tries to create a storage account, which the policy should refuse | Two counts, then `True` | 5 min |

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

## 5. The evaluation: I run it, on your go

**[£] You don't run the evaluation: I do.** I run it from this computer, against the gateway, as the two test clients.
- **Each run needs its own go from you.** A go covers one run only. It doesn't cover the next run, or running a failed one again.
- **The estimate comes first.** Before each run I give you its estimate (the questions, the tokens and the cost in pounds), then wait for your go.
- **The spending limits:** I stop and ask if the spend so far, from your Cost Management, passes £10. At £20 the session stops, whatever is left to run.

The order in the plan:
1. the default path on the golden sets and the harder set;
2. both attack sets. These need the attack documents and tickets, which you add first. **[Azure] [£]** `pwsh infra/deploy/session.ps1 -Step Upload -Attacks`, and a deploy with `$env:TF_VAR_attack_data = "true"` (steps 9 and 10), then `session.ps1 -Step Migrate` and `session.ps1 -Step Index`. They change other questions' answers, so they come last;
3. the other paths on the harder set, if the cost so far allows.

## 6. Tear down, the same day

| | Marks | Command | What you should see | Time |
|---|---|---|---|---|
| 20 | **[Entra]** | `pwsh infra/entra/teardown.ps1 -Azure` | "Removed the deployed sign-in and sign-out addresses…", "Removed the federated credential…", and the two roles removed. The app registrations stay, for local use | 1 min |
| 21 | | `pwsh infra/deploy/teardown.ps1` | A destroy plan for the policy and one for the workload: "Saved the … destroy plan: *n* to delete." Check that nothing is to be created | 3–5 min |
| 22 | **[Azure]** | `pwsh infra/deploy/teardown.ps1 -Apply`. Deletes everything the deploy made | "Destroyed the policy configuration." and "Destroyed the workload configuration." **Note the time: API Management's charge stops here** | 20–40 min |
| 23 | | `pwsh infra/deploy/leftovers.ps1` | "None." under resources and policy objects. Under soft-deleted resources: the Key Vault, which purge protection keeps for 90 days at no cost, and perhaps the AI services accounts and API Management | 1–2 min |
| 24 | **[Azure]** | `pwsh infra/deploy/leftovers.ps1 -Purge`, then `pwsh infra/deploy/leftovers.ps1` again | "Purged by this run: …", then only the Key Vault under soft-deleted resources | 2–5 min |
| 25 | | Close the window, or `Remove-Item env:TF_VAR_*` | Nothing | – |

**If the destroy stops part-way,** it says so and prints the commands to make a new destroy plan and apply it. Run them, then step 23. Paste the output if it fails twice.

**What may be left, and what it costs:**
- **The state storage:** pennies a month. It keeps the state between sessions. To remove it: **[Azure]** `pwsh infra/deploy/bootstrap-state.ps1 -Remove`.
- **The Key Vault:** soft-deleted for 90 days and can't be purged. It costs nothing, and the next deploy recovers it.
- **The app registrations:** free, and kept for local use. **[Entra]** `pwsh infra/entra/teardown.ps1` removes them.

**The next day:** in the portal's Cost Management, filter by the tag `app = agenticai` and paste the total. Cost data lags by several hours, sometimes a day. It goes in [Running on Azure](azure-run.md) as the session's cost.
