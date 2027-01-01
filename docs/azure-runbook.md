# Runbook: one session on Azure

Every command for one session, in order: what you should see after each, and roughly how long it takes. Run them yourself, in one PowerShell 7 window at the root of the repository, on `main` after `git pull`. Problems with the tools, Docker, Git, the Azure CLI's sign-in or the tenant are in [Troubleshooting](troubleshooting.md).

**Keep the output of step 3 (`az login`) to yourself.** It lists your subscriptions with their ids, and shows your tenant and your user name. Don't save it in a file, a log or an issue. Apart from that step, nothing here prints a tenant id, a subscription id, a domain or a user name, so the output of any other step can be kept as a record or quoted in an issue.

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

> **Cost.** API Management Basic v2 costs about £3.76 a day (£0.157 an hour) in UK South from the apply until the teardown, with or without traffic, and more in some regions: about £4.94 a day (£0.206 an hour) in Sweden Central. The amounts in this runbook are UK South's; the scripts read the price for `location` in `tenant.local.json`. The rest is free tiers or pennies, apart from the evaluation, which section 5 prices before each run. This runbook plans for about £7 a session, and stops at £20 whatever is left to run. Tear down the same day.

**The times are estimates.** None of these steps has run on Azure yet. The first session records the real times in [Running on Azure](azure-run.md). Without the evaluation, a session should take about 1½ to 2½ hours, which is £0.25 to £0.40 of API Management.

**If any step prints something you don't expect, stop there. Don't change a setting to get past it.** Each section says what an unexpected result means, what to check and what to do. A failed step leaves things as they are, and the teardown at the end removes everything. What must still be confirmed on Azure, and what to do if each fails, is in [Running on Azure](azure-run.md#must-confirm-on-azure).

## Before the day

| | Marks | Command | What you should see | Time |
|---|---|---|---|---|
| 1 | | Check the test clients' secrets, which last 30 days: see [below](#check-the-test-clients-secrets). The Azure CLI must be signed in, as in step 3 | Two dates, both after the session | 1 min |
| 2 | | Run the **Images** workflow on `main` and make the six packages public: see the README's [Deploy to Azure](../README.md#deploy-to-azure), step 2. Then check them: see [below](#check-the-images) | A green run, whose summary says "Set TF_VAR_image_tag to" a commit. Then "Checked 6 images: every check passed." | 15 min |
| 2a | | Sign in locally with Entra ID and ask one question: see [below](#check-the-sign-in-locally). Azure runs with Entra ID, and the development sign-in that local runs use by default skips the web app's token for the API | Your role in the header, then an answer with a source | 10 min |

### Check the test clients' secrets

```powershell
$ids = @{}
dotnet user-secrets list --project src/AppHost |
    Select-String '^EntraTests:(\w+):ClientId = (.+)$' |
    ForEach-Object { $ids[$_.Matches[0].Groups[1].Value] = $_.Matches[0].Groups[2].Value.Trim() }
foreach ($client in $ids.Keys) {
    $latest = az ad app credential list --id $ids[$client] --output json | ConvertFrom-Json |
        ForEach-Object { [datetimeoffset]$_.endDateTime } | Sort-Object | Select-Object -Last 1
    "$client expires {0:d MMMM yyyy HH:mm zzz}" -f $latest
}
```

The latest date is found in PowerShell, not with `--query`. On Windows, `--query "max([].endDateTime)"` stops with "--output was unexpected at this time", and the failed command shows an application id on the screen.

You should see `DocumentsAndData expires …` and `DocumentsOnly expires …`. If either date is before the end of the session, renew them before deploying: `pwsh infra/entra/teardown.ps1`, then `pwsh infra/entra/setup.ps1`. **[Entra]** That deletes the app registrations and makes new ones with new client ids, which step 6 below then picks up.

Step 2 publishes packages to GitHub, not Azure, and costs nothing: Actions minutes are free for a public repository.

### Check the sign-in locally

From the commit you will deploy:

```powershell
dotnet run --project src/AppHost -- --Auth:Mode=Entra
```

When **web** is healthy in the dashboard:

1. Open `https://localhost:5301` in a new private browser window, so that no cookie from an earlier run is used.
2. Sign in with an account that has `Chat.DocumentsAndData`.
3. Check that the header shows **Documents and data**. **Role unknown** means the web app couldn't get a token for the API, or the API didn't answer.
4. Choose an example question, send it, and wait for the answer and its source.

Then stop the app with Ctrl+C. If the header says **Role unknown**, or the answer doesn't arrive, don't deploy: the deployed app would fail the same way. The **web** resource's console log in the dashboard names the error. Record it in an issue.

### Check the images

```powershell
pwsh infra/deploy/inspect-images.ps1 -Tag <the commit in the workflow's summary>
```

It pulls each of the six images without credentials, as Container Apps will, and prints PASS, FAIL or NOTE for each check:
- **Public:** it can be pulled without signing in.
- **User:** it runs as a user other than root.
- **Environment:** none of its variables looks like a secret. Only their names are shown.
- **Revision:** its revision label, if it has one, names the commit.
- **Files:** nothing in the app's folder looks like a key, a token or a password, and its settings files hold no GUIDs, email addresses or tenant domains. A finding names the file and the kind of match, never the value.
- **Settings:** each settings file is the same as the repository's at that commit.

It needs Docker and the commit in your clone (`git pull`), and changes nothing in GitHub or Azure. It removes the images it pulled when it ends. What each FAIL means:
- **Public:** the package is still private. Make it public, as in step 2, and run the check again.
- **Files, Environment or Settings:** the image holds something that isn't in the repository, or that looks like a secret. Don't deploy that tag. Find where it came from, fix it on `main`, run the workflow again and check the new tag.
- **User or Revision:** don't deploy that tag. Record it in an issue.

A NOTE is information only, for example an image without a revision label, which leaves the tag as the only record of the commit.

## Rehearsal, on an earlier day

Steps 1 to 9 cost nothing, or pennies, so you can run them on an earlier day to check your tools, the sign-in and the plan. Nothing billed by the hour exists until step 10.
- **What they leave behind:** step 8 creates the state storage, which costs pennies a month. Keep it for the session; **[Azure]** `pwsh infra/deploy/bootstrap-state.ps1 -Remove` removes it. Step 9 only saves a plan, and changes nothing in the workload.
- **On the day itself:** start again at step 3, in a new window, set the variables (step 6) again, and **run step 9 again before step 10.** `deploy.ps1 -Apply` applies the last saved plan as it stands, with the image tag and settings it was made with.
- **If the rehearsal stops at a FAIL,** the FAIL line says what was found and what is needed. Fix that, for example by installing a newer tool, and run step 7 again. Nothing billed has been created, so there is nothing to tear down apart from the state storage.

**The tools, and what checks them.** The preflight (step 7) checks every tool the session needs, and prints PASS or FAIL with the version it found and the version needed. It doesn't check Docker, because the session doesn't need it, and it says so.

| Tool | Version needed | What the preflight checks | Check it yourself |
|---|---|---|---|
| PowerShell | 7.2 or later | Every script, the preflight included, refuses to start on an older version | `pwsh --version` |
| Terraform | 1.17 or a later 1.x, as `required_version = "~> 1.17"` in the Terraform asks | Its version, and that it is installed | `terraform version` |
| Azure CLI | 2.85 or later: the version the Entra ID scripts ran with against a real tenant. Nothing older has been tried | Its version, and that it is installed and signed in to the pinned tenant and subscription | `az version` |
| .NET SDK | 10.0.404 or a later 10.0 SDK, as `global.json` asks. A newer major version, such as 11, doesn't count | Its version, and that it is installed. `dotnet user-secrets` needs it in steps 1 and 6, and so does `verify.ps1` | `dotnet --list-sdks` |
| Git | 2.0 or later. The session uses only `git pull` and `git check-ignore`, which every Git 2 has | Its version, and that it is installed | `git --version` |
| Docker | Needed only for the image check before the day (`inspect-images.ps1`). The session itself doesn't need it: Terraform and the other scripts run without it, and GitHub Actions builds the images | Nothing: it prints "Docker : not checked" with the reason | `docker version` |

## 1. Sign in and check

| | Marks | Command | What you should see | Time |
|---|---|---|---|---|
| 3 | | `az login --tenant (Get-Content infra/entra/tenant.local.json -Raw \| ConvertFrom-Json).tenantId`, which reads the tenant id from the file, so you don't type it | The browser sign-in, then a list of your subscriptions **with their ids: keep it to yourself**. If it asks you to pick a subscription, press Enter to change nothing: step 4 selects it | 1 min |
| 4 | | Select the subscription, and confirm it is the pinned one: see [below](#select-the-subscription) | The names of your subscriptions, then `Selected the pinned subscription: True` and `Signed in to the pinned tenant: True` | 1 min |
| 5 | | **The first session only:** pin the subscription in the git-ignored file: see [below](#pin-the-subscription-the-first-time-only). Later sessions skip it | `Pinned the CLI's default subscription.` and `Git ignores the file: True` | 1 min |
| 6 | | Set the variables: see [below](#the-variables) | Nothing. They last only as long as this window | 1 min |
| 7 | | `pwsh infra/deploy/preflight.ps1` | PASS for every check, and "Ready to deploy." Any FAIL: stop, and see [below](#if-the-preflight-fails) | 1–2 min |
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
- **If it says `False` on a later session,** two subscriptions may share the name. Select the pinned one by its id, read straight from the file so that the id is never shown: `az account set --subscription $pins.subscriptionId`. Then run the check again.
- **If it still says `False`, stop.** Don't edit the file to make it match, and don't go on to step 7, which refuses anyway. What the two lines mean:
  - **`Signed in to the pinned tenant: False`:** the CLI is signed in to another directory. Run step 3 again, which signs in to the tenant in the file.
  - **The tenant is `True` but the subscription is `False`:** the account can't select the pinned subscription. It may have been cancelled, moved to another directory, or the file may hold an old id. In the portal, open **Subscriptions** and check that the Visual Studio Enterprise subscription is listed and active. If the file holds an old id, select the right subscription by name and do step 5 again, which rewrites it.

The preflight (step 7) makes the same comparison and refuses to go on if they differ.

### Pin the subscription and the region, the first time only

The deploy scripts change only the subscription named in `infra/entra/tenant.local.json`, and put every resource in its `location`. Git ignores that file, so the ids in it are never committed. It holds two ids and the region, in this format:

```json
{
  "tenantId": "<your tenant id>",
  "subscriptionId": "<the Visual Studio Enterprise subscription's id>",
  "location": "uksouth"
}
```

`location` is a region's name as Azure spells it, in lower case with no spaces, such as `uksouth` or `swedencentral`. Without it, the region is `uksouth`. It is set only here: the scripts give Terraform the same value, and the location policy allows only that region. Changing it while the workload is deployed stops the scripts: tear down first. Choose a region where Azure SQL lets your subscription create a server, which the preflight checks, and keep in mind that API Management's price differs between regions.

`tenantId` is already there from the Entra ID setup. This writes `subscriptionId` from the CLI's selected subscription, which step 4 chose, and keeps the rest of the file. It writes nothing if the CLI is signed in to another tenant, and it prints no id:

```powershell
$path = 'infra/entra/tenant.local.json'
$pins = Get-Content $path -Raw | ConvertFrom-Json -AsHashtable
$account = az account show --output json | ConvertFrom-Json
if ($account.tenantId -ne $pins.tenantId) {
    'The CLI is signed in to another tenant. Nothing was written: stop.'
} else {
    $pins.subscriptionId = $account.id
    $pins | ConvertTo-Json | Set-Content $path
    "Pinned the CLI's default subscription."
}
git check-ignore --quiet $path; "Git ignores the file: $($LASTEXITCODE -eq 0)"
```

Then run the check in [step 4](#select-the-subscription) again: both lines should say `True`.

**If `Git ignores the file` says `False`, stop before anything else: the file must never be committed.** Don't run `git add` or `git commit`. Check:
- that the window is at the root of the repository, where `infra/entra/tenant.local.json` is the right path;
- that `.gitignore` still has the line for `infra/entra/tenant.local.json`. `git check-ignore --verbose infra/entra/tenant.local.json` names the rule that ignores it, and prints nothing if none does;
- that `git status --short infra/entra` doesn't list the file. If it shows it as staged, `git restore --staged infra/entra/tenant.local.json` unstages it without changing it.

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

Don't set `TF_VAR_location`: the scripts set it from `location` in `tenant.local.json`, and stop if it is already set to something else.

### If the preflight fails

Every FAIL line says what it found and what it needs. Nothing has been created, so fix the cause and run step 7 again.

| FAIL | What it means | What to do |
|---|---|---|
| A tool, under **Tools** | The tool is missing, or older than the version in the table above | Install or update it, open a new window so that `PATH` is read again, and start from step 3 |
| **Tenant and subscription** | The CLI isn't signed in to the pinned tenant, its default subscription isn't the pinned one, or the subscription isn't a Visual Studio subscription with its spending limit on. The detail says which | Steps 3 and 4 again. The scripts deploy only where a spending limit stops the services, so don't change the check. The other checks are skipped until this passes |
| **Your role** | You aren't an Owner of the subscription, which the deploy needs to create role assignments and the policy definition | Use an account that is an Owner, or ask the subscription's owner for the role |
| **Region** | `location` in `tenant.local.json` isn't a region this subscription can use, or its name is too long for the Cosmos DB account's name | Change `location`. `az account list-locations --query "[].name" --output tsv` lists the regions |
| **Azure SQL** | The subscription may not create a server in the region, or whether it may couldn't be read | The line gives Azure's reason, and the line after it names regions where it can. Change `location` to one that also offers both models, and run step 7 again. To stay in the region, ask for an exception with a support request of the type "Service and subscription limits" ([decision 27](adr/0027-deployment-and-region.md)) |
| A provider, under **Resource providers** | The provider isn't registered in the subscription, or doesn't offer a resource type in the region | The detail prints the `az provider register` command to run. Registering is free. If a type isn't offered in the region, choose another `location` |
| **AI services SKUs** | The region doesn't offer a SKU the deployment uses, or the subscription may not use it there | Choose another `location` |
| **The workload is deployed in another region** | A deployment from an earlier session is in a different region from `location` | Set `location` back to the region the line names and tear down, then change it |
| A tier, under **Free tiers** | The subscription already has the one free AI Search service, Document Intelligence F0 account or free Cosmos DB account it may have, or all 10 free Azure SQL databases are in use | Find them with the commands in the README's [Deploy to Azure](../README.md#deploy-to-azure). Delete one that is no longer needed, or don't deploy to this subscription |
| A check that "didn't answer within" a number of seconds | A tool, or an Azure CLI call, didn't answer in time and was stopped. A tool is given 10 seconds, or `-TimeoutSeconds`, and an Azure CLI call 30, or `-AzureTimeoutSeconds`. After an Azure CLI call times out, the Azure checks left are skipped, because each would wait as long again | The detail gives the likely cause. For the Azure CLI it is usually a slow or blocked network, or a sign-in that needs renewing: check the connection and any proxy, run `az account show` to see whether it answers, and sign in again with `az login` if it asks |
| A model, under **Models** | The model isn't offered as Global Standard in the region, or the free quota is less than the deployment needs | Check the quotas in the Foundry portal for the region. A WARN that the quota wasn't found means the same check, by hand |

## 2. Deploy

| | Marks | Command | What you should see | Time |
|---|---|---|---|---|
| 9 | | `pwsh infra/deploy/deploy.ps1` | The plan, then "Saved the plan: *n* to create, 0 to change, 0 to replace, 0 to delete. Nothing has been changed yet." Anything to change, replace or delete on a first deploy: stop, and see below | 3–5 min |
| 10 | **[Azure] [£]** | `pwsh infra/deploy/deploy.ps1 -Apply`. Creates the whole workload. **API Management's hourly charge starts** | "Applied. Next, the policy", then "Deploy finished at" a time, the cost warning and the teardown commands. **Note the time: API Management's charge started at this apply** | 25–45 min |
| 11 | **[Azure]** | `pwsh infra/deploy/deploy.ps1 -Part policy`, then `pwsh infra/deploy/deploy.ps1 -Part policy -Apply` | "Saved the plan: … 0 to delete", then "Applied." | 2–3 min |

**If the first plan changes, replaces or deletes anything,** don't apply it. A first deploy should only create. It means the state already holds resources, usually from an earlier session that wasn't torn down. Run `pwsh infra/deploy/leftovers.ps1` to list what exists by tag. If an earlier session's resources are there, tear them down (steps 20 to 24), then start again at step 9.

**If the apply stops.** It prints "The apply stopped part-way" and the teardown commands. Don't change a setting to get past it. Read the error's first lines, which name the resource and the reason:
- **AI Search refuses keys turned off on the Free tier.** The Free tier can't run without keys. Don't turn keys on: anyone holding a key could then read the index without Entra ID. Tear down (steps 20 to 24). The choice is then between deploying AI Search Basic, by setting `search_sku = "basic"` in `infra/terraform/profiles/demo.tfvars`, about £1.85 a day more, and not deploying.
- **The apply waits on Data API builder.** It can't start until the migrator has run. If the apply sits on the Data API builder app for more than 20 minutes, run **[Azure] [£]** `pwsh infra/deploy/session.ps1 -Step Migrate` in a second window with the same variables, and let the apply carry on. If the apply has already failed on it, run that command, then steps 9 and 10 again: the new plan should create only what is missing.
- **`RequestDisallowedByPolicy`.** A policy refused a resource. If it names a policy from `infra/policy`, the Terraform and the policy disagree: tear down, and report it as a bug in an issue, quoting the policy's name. If it names a policy that isn't in this repository, it was assigned to your subscription by someone else, and the deployment can't go ahead there without them.
- **A quota, capacity or "already exists" error.** Quota and capacity errors name the service and the region: the region may have no capacity for that tier today. "Already exists" or a soft-delete conflict usually means a resource from an earlier session: run `pwsh infra/deploy/leftovers.ps1`, and `-Purge` if it lists soft-deleted resources, then steps 9 and 10 again.
- **A network error or a timeout.** Run steps 9 and 10 again. The new plan creates only what is missing.
- **Anything else:** tear down (steps 20 to 24), and record the error in an issue, with any ids taken out.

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
| 16 | **[Azure] [£]** | `pwsh infra/deploy/verify.ps1`. Four questions: a few thousand tokens and a few Content Safety checks, well under a penny. Writes chat turns and usage counts to Cosmos DB | PASS lines, then "17 checks: … 0 failed". The two telemetry checks may say WAIT. Any FAIL: stop, and see [below](#if-a-check-fails) | 3–5 min |
| 17 | **[Azure] [£]** | Open the web app's address (the `addresses.web` Terraform output) in a browser, sign in, and ask one documents question and one data question | Two answers with sources | 5 min |
| 18 | | Five minutes later: `pwsh infra/deploy/verify.ps1 -Only Telemetry` | PASS for the token metric and the trace, and "the web app is in it" | 1 min |

To read the web app's address without printing anything else: `terraform -chdir=infra/terraform output -json addresses | ConvertFrom-Json | Select-Object -ExpandProperty web`. Treat it as private: it isn't secret, but it doesn't go in the repository or a log.

The rate-limit check in step 16 leaves the documents and data test client throttled for up to a minute. Wait a minute before the evaluation.

### If a job fails

`session.ps1` prints the failed job's last log lines, with ids and names hidden, then "Not ready" and stops. If the log hasn't arrived yet, run the same step again a few minutes later with `-LogsOnly`, which reads the log and starts nothing: for example `pwsh infra/deploy/session.ps1 -Step Migrate -LogsOnly`. Don't start the next job until the failed one succeeds.
- **The migrator:** an error about signing in to SQL means the server didn't accept the migrator's identity as its Entra administrator. See the SQL row of [Must confirm on Azure](azure-run.md#must-confirm-on-azure). An error on a statement names it. Running the migrator a second time should be safe, but that is still to be confirmed on Azure (the migrator row of the same table): run `session.ps1 -Step Migrate` once more, and if it fails the same way, tear down and record the error in an issue.
- **The indexer:** an error that names Blob storage, Document Intelligence, the embeddings or AI Search names the service that refused. A refusal (401 or 403) usually means a role assignment hasn't started to work yet: wait five minutes and run `session.ps1 -Step Index`. If it fails the same way twice, tear down and record the error in an issue.

### If a check fails

`verify.ps1` prints one line for each check, with the detail after it. Change nothing to make a check pass. WAIT isn't a failure: telemetry arrives a few minutes late, so run step 18 five minutes later.

| Check that fails | What it usually means | What to check |
|---|---|---|
| The gateway refuses a request with no token, or a token for another audience | The gateway's token check isn't in force | That step 10 finished. The detail shows what the gateway answered instead of 401 |
| The models API refuses a caller that is not one of the apps | The models API admits callers it shouldn't | That step 10 finished. Don't use the deployment until this passes |
| A test client gets its role | Step 13 or the Entra ID setup didn't give the role, or the token predates it | Step 13's output, then wait five minutes and run step 16 again |
| A documents question is answered, Foundry answers through the gateway | The API can't reach Foundry through the gateway, or couldn't read Key Vault at start-up | The detail's status code. See the Foundry token row of [Must confirm on Azure](azure-run.md#must-confirm-on-azure) |
| Embeddings and AI Search find passages, or Document Intelligence extracted a Word document | The index is empty or incomplete | That step 15 ended with "Ready." and "The indexer job ended: Succeeded" |
| The documents answer is right, or the data answer is right | An answer came back, but not the expected one | The detail shows what was expected. One wrong answer can be the model: run step 16 once more. Twice wrong is a failure to record |
| Cosmos DB keeps the conversation | The follow-up wasn't answered from the stored conversation | The detail. A reply with no session means the API didn't store the turn |
| The MCP server reads Azure SQL through Data API builder | A call between the services was refused, or the database is empty | That step 13 ran before any question: see the note above step 15. That the migrator succeeded in step 15 |
| The documents-only client gets no data tool | The documents-only role reached the data tools | Don't use the deployment until this passes. It is a fault in the role checks: record it in an issue |
| Content Safety Prompt Shields blocks a prompt attack | The attack wasn't blocked | The detail shows what came back. Don't turn the guard off |
| The gateway limits each caller | No request was refused with 429 | The detail lists the status codes seen |
| The gateway records the tokens each caller used: FAIL | The metric has no Caller dimension | See the token metric row of [Must confirm on Azure](azure-run.md#must-confirm-on-azure). It is recorded, not fixed by hand |
| The trace check: FAIL | Some services were still missing from the trace after the wait | The detail names those found and those missing. See the trace row of [Must confirm on Azure](azure-run.md#must-confirm-on-azure) |
| "The gateway gave no answer within four minutes" | The gateway or the app didn't answer in time | Run step 16 again. If it happens twice, check in the portal that the container apps are running, then tear down if they aren't |

## 4. Policy evidence

| | Marks | Command | What you should see | Time |
|---|---|---|---|---|
| 19 | **[Azure]** | The compliance summary and one deny, below. The deny test tries to create a storage account, which the policy should refuse | Two counts, then `True` | 5 min |

```powershell
$rg = terraform -chdir=infra/terraform output -raw resource_group_name
az policy state summarize --resource-group $rg --query "results.{nonCompliantResources:nonCompliantResources, nonCompliantPolicies:nonCompliantPolicies}" --output json
# A storage account that breaks only the public blob access policy: it has every mandatory tag, the workload's region and no
# shared keys, so no other policy refuses it. Prints True only if the refusal names that policy. The error itself holds
# ids, so it stays in $refusal and isn't printed.
$location = (Get-Content infra/entra/tenant.local.json -Raw | ConvertFrom-Json).location ?? 'uksouth'
$name = "stdeny$(Get-Random -Minimum 100000 -Maximum 999999)"
$refusal = az storage account create --name $name --resource-group $rg --location $location --sku Standard_LRS `
    --allow-blob-public-access true --allow-shared-key-access false `
    --tags app=agenticai env=demo criticality=low costcenter=demo opsteam=demo --only-show-errors 2>&1 | Out-String
$refusal -match 'RequestDisallowedByPolicy' -and $refusal -match '4fa4b6c0-31ca-4c0d-b10d-24b96f62a751|deny-public-blob-access'
```

`4fa4b6c0-31ca-4c0d-b10d-24b96f62a751` is the id of Azure's built-in policy "Storage account public access should be disallowed", the same for everyone, and `deny-public-blob-access` is its name in `infra/policy/main.tf`.

A new deployment's compliance can take up to 30 minutes to appear. If the counts are empty, run `az policy state trigger-scan --resource-group $rg` and try again later.

**If the deny test prints `False` instead of `True`,** don't print `$refusal`: it holds the subscription id. First check whether the account was created: `[bool](az storage account show --name $name --resource-group $rg --query name --output tsv 2>$null)`.
- **`True`: the account was created, so the policy didn't deny it.** Delete it at once with **[Azure]** `az storage account delete --name $name --resource-group $rg --yes`, so that it can't block the teardown. Check that step 11 ended with "Applied.": the policy may not be assigned. A new assignment can take up to 30 minutes to take effect, so try once more later with a new name. If it still isn't denied, record it in [Running on Azure](azure-run.md) as not working.
- **`False`: something else refused it.** `$refusal -match 'RequestDisallowedByPolicy'` prints `True` if a policy refused it: then another policy, such as the tag or region rules, caught it first, which means the test account no longer breaks only the one rule. Otherwise the name may already be taken: run the test again, which picks a new name.

## 5. Run the evaluation

**[£]** The evaluation asks the deployed app every question in a set, through the gateway, as the two Entra test clients from `setup.ps1`. It spends model tokens and Content Safety checks, so price each run first, from the table below, and start each run only when the spend so far allows it.

**The spending limits.** Before each run, work out the spend so far with the cost check. Give it the time step 10 started, and the estimates of the runs already made, as `evaluate.ps1` printed them:

```powershell
pwsh infra/deploy/cost.ps1 -AppliedAt '<the time step 10 started, for example 2026-12-10 10:05>' -RunEstimates <the estimates so far, for example 0.22,0.10>
```

It reads only. It shows Cost Management's total for the resources tagged `app = agenticai`, by service, then "Spend so far, for the limits: £…": the larger of that total, and the hours since step 10 at API Management's price in the region plus the estimates. **Cost Management data lags actual use by several hours, sometimes a day,** so on the day the second figure is usually the larger. If Cost Management refuses the query, the script shows the portal steps and the second figure alone: take the larger of that and the portal's total.
- **Don't start a run** if the spend so far plus its estimate passes £10. `evaluate.ps1` refuses it.
- **At £20, tear down at once** (step 20), whatever is left to run.

**Run one set at a time:**

```powershell
pwsh infra/deploy/evaluate.ps1 -Set tools -Release <release name> -SpentSoFar <the spend so far>
```

`-Set` takes one of `tools`, `held-out`, `documents`, `multi-turn`, `multi-turn-held-out`, `harder`, `attacks-tuning` or `attacks-held-out`. The script:
1. prints the estimate first: the questions asked, the tokens, the Content Safety records and the cost in pounds;
2. refuses to start if the spend so far plus the estimate would pass £10, and at £20 says to tear down;
3. checks the tenant and the subscription, as every script here does, and reads the gateway's address from the Terraform state without printing it;
4. asks you to type `yes`, and starts nothing on any other answer;
5. runs the evaluation for that set, with ids, addresses and names hidden in what it prints, then prints the estimate to add to the runs made.

`-WhatIf` prints the estimate and the limit check, and calls nothing. The results are saved under the `foundry` profile with labels that say what was deployed, taken from the deploy's variables:
- **The images:** `TF_VAR_image_tag`, as set in step 6. The script stops if it isn't set.
- **The path:** `TF_VAR_chat_mode` if it is set, otherwise `SingleAgent`, the Terraform default. `-ChatMode` overrides it.
- **The models:** the Terraform defaults. If `TF_VAR_chat_model` or `TF_VAR_embedding_model` is set, the script asks for the deployed names with `-ChatModel` and `-EmbeddingModel`. The estimate is priced for `gpt-5.4-nano` only, so the script refuses another chat model, even with `-WhatIf`, until its prices are added to the script.

**The attack sets** come last, because they need the attack documents and tickets, which change other questions' answers. Add them first: **[Azure] [£]** `pwsh infra/deploy/session.ps1 -Step Upload -Attacks`, a deploy with `$env:TF_VAR_attack_data = "true"` (steps 9 and 10), then `session.ps1 -Step Migrate` and `session.ps1 -Step Index`. Then run each attack set with `-Set attacks-tuning` or `-Set attacks-held-out`, adding `-AttackDataDeployed` to confirm that the attack data is there:

```powershell
pwsh infra/deploy/evaluate.ps1 -Set attacks-tuning -Release <release name> -SpentSoFar <the spend so far> -AttackDataDeployed
```

Each run saves its results under `tests/EvaluationTests/results` and rewrites the [evaluation page](evaluation.md) from them. A run that stops with a network error can be run again; one that stops for any other reason has spent tokens, so check the error before running it again.

**The other paths** need a deploy with a different `chat_mode` (steps 9 and 10), with `TF_VAR_chat_mode` still set to match when `evaluate.ps1` runs. Their estimate is at twice the tokens. Run them on the harder set only, and only if the spend so far allows.

### The estimate for each run

**How it is calculated.** A run's estimate is the number of questions asked, times the cost of one question:
- **Tokens:** 12,500 input tokens at $0.20 per million, and 3,200 output tokens, reasoning included, at $1.25 per million: `gpt-5.4-nano`'s Global Standard prices, at £0.7625 to the dollar. That is about £0.0019 and £0.0031.
- **Content Safety:** 16 text records at £0.286 per 1,000, for the question and the passages and rows it reads: about £0.0046.

That is about **£0.01 a question on the default path.** `evaluate.ps1` uses these figures, and rounds each estimate up to the penny. They are planning figures with a 50% margin, not measurements. After the first run, the evaluation page shows the real tokens per question, and Cost Management shows the Foundry and Content Safety costs once they appear. If either is higher than these figures, the script's estimates are too low by the same proportion: allow for that in the spend so far.

| Run | Questions asked | Estimate |
|---|---|---|
| `tools` | 23 | £0.22 |
| `held-out` | 10 | £0.10 |
| `documents` | 25 | £0.24 |
| `multi-turn` | 32 turns | £0.31 |
| `multi-turn-held-out` | 36 turns | £0.35 |
| `harder` | 63 turns | £0.61 |
| Attacks, `tuning` | 19, and up to 3 more for the attack on another user's data | £0.21 |
| Attacks, `held-out` | 26, and up to 6 more | £0.31 |
| **The default path, every set above** | **about 240** | **about £2.35** |
| Another path on `harder` | 63 turns, at about twice the tokens: the multi-agent path used 1.7 times the single agent's tokens on `local-gpu` | about £0.92 |

## 6. Tear down, the same day

| | Marks | Command | What you should see | Time |
|---|---|---|---|---|
| 20 | **[Entra]** | `pwsh infra/entra/teardown.ps1 -Azure` | "Removed the deployed sign-in and sign-out addresses…", "Removed the federated credential…", and the two roles removed. The app registrations stay, for local use | 1 min |
| 21 | | `pwsh infra/deploy/teardown.ps1` | A destroy plan for the policy and one for the workload: "Saved the … destroy plan: *n* to delete." Check that nothing is to be created. If the resource group holds the action group that Azure adds with Application Insights, it also says: "The resource group also holds the action group "Application Insights Smart Detection"… -Apply deletes it, by that name, before the destroy." Nothing has been changed yet | 3–5 min |
| 22 | **[Azure]** | `pwsh infra/deploy/teardown.ps1 -Apply`. Deletes everything the deploy made, and that action group | "Destroyed the policy configuration.", then "Deleted the action group "Application Insights Smart Detection"…" if step 21 said it was there, then "Destroyed the workload configuration." **Note the time: API Management's charge stops here** | 20–40 min |
| 23 | | `pwsh infra/deploy/leftovers.ps1` | "None." under resources and policy objects. Under soft-deleted resources: the Key Vault, which purge protection keeps for 90 days at no cost, and perhaps the AI services accounts and API Management | 1–2 min |
| 24 | **[Azure]** | `pwsh infra/deploy/leftovers.ps1 -Purge`, then `pwsh infra/deploy/leftovers.ps1` again | "Purged by this run: …", then only the Key Vault under soft-deleted resources | 2–5 min |
| 25 | | Close the window, or `Remove-Item env:TF_VAR_*` | Nothing | – |

**If the destroy stops part-way,** it says so. The saved plan has already been deleted, so a fresh one is needed: run step 21 again, read the plan, then step 22, then step 23. If it stops at the resource group with "the Resource Group still contains Resources", open the group in the portal and note the type and name of each resource left: the destroy deletes the group only once it is empty. **If it fails twice:**
- run `pwsh infra/deploy/leftovers.ps1`, which lists by tag what is still there;
- in the portal, open the resource group and delete what is left. API Management is the one that costs by the hour, so check it first;
- run step 23 again, until it says "None." under resources.

**What may be left, and what it costs:**
- **The state storage:** pennies a month. It keeps the state between sessions. To remove it: **[Azure]** `pwsh infra/deploy/bootstrap-state.ps1 -Remove`. The script creates it itself, not Terraform; moving it into Terraform after the first session is [issue 55](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/55).
- **The Key Vault:** soft-deleted for 90 days and can't be purged. It costs nothing, and the next deploy in the same region recovers it. The names include the region, so **after changing `location`** the next deploy makes a new vault, and the old one stays soft-deleted under its old name until Azure removes it. `leftovers.ps1` then reports it as another soft-deleted Key Vault with a similar name.
- **The app registrations:** free, and kept for local use. **[Entra]** `pwsh infra/entra/teardown.ps1` removes them.

**The next day:** run `pwsh infra/deploy/cost.ps1 -Since <the session's date, for example 2026-12-10>` and note the total. Cost data lags by several hours, sometimes a day, so run it again the day after if the total is still growing. It goes in [Running on Azure](azure-run.md) as the session's cost.
