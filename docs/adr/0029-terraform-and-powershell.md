# 29. Terraform defines the Azure resources, and PowerShell 7 does the rest

**Status:** accepted. Version 1.0.0. December 2026.

## In short

Terraform defines every Azure resource. PowerShell 7 does what Terraform can't or shouldn't do:
- guards: the tenant, the subscription and the spending limit;
- preflight checks;
- running jobs;
- verification and evidence;
- cleanup.

PowerShell 7 is required on every platform. One script breaks the rule today: `bootstrap-state.ps1` creates the Terraform state storage itself. [Issue 55](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/55) moves it into Terraform, after the first Azure session.

## Context

The deployment is Terraform: the workload in `infra/terraform` and the policy in `infra/policy`. Around it are PowerShell scripts that guard, check, run, verify and clean up. Without a rule, resources could start being created in scripts. A resource created in a script:
- isn't planned or shown as a diff before it changes;
- isn't in any state, so a destroy doesn't remove it;
- is found afterwards only if the leftovers check happens to look for it.

## Options

| Option | Verdict |
|---|---|
| Everything in scripts, through the Azure CLI | No plan to read before a change, no state, and no destroy that knows what was made |
| Everything in Terraform, including running jobs, uploading data and verifying | Terraform describes what should exist. It isn't built to run things: `local-exec` and `null_resource` would hide actions in the state and run them again when it suits Terraform. A guard written as a Terraform precondition runs only after Terraform has started and read the state, which is too late to refuse. |
| **Terraform for resources, PowerShell 7 for the rest** | **Chosen** |

## Decision

- **Terraform defines every Azure resource** that the deployment creates, changes or deletes. That includes role assignments, diagnostic settings and policy objects. Scripts run Terraform, but never create a resource around it.
- **PowerShell 7 does what Terraform can't or shouldn't:**
  - **guards,** before Terraform starts. Every script refuses any tenant or subscription but the pinned one. The scripts that create or use the workload also refuse a subscription that isn't enabled, isn't on a Visual Studio offer, or doesn't have its spending limit on. Cleanup skips those three checks, so it still works once the limit has been reached or turned off. That covers the teardown, the leftovers check and `bootstrap-state.ps1 -Remove`, which call the guard with `-Cleanup`;
  - **preflight checks:** the tools, quotas, free tiers and soft-deleted names, read only;
  - **running Terraform safely:** a plan saved to a file, an apply of only that plan, and ids and names hidden in what it prints;
  - **running jobs:** starting the migrator and indexer job executions, which are actions, not resources;
  - **data:** uploading the sample documents, which are blobs in a container that Terraform defines;
  - **verification and evidence:** checks through the gateway, and queries of Log Analytics;
  - **cleanup that Terraform can't do:** purging soft-deleted resources left behind after a destroy, and the leftovers check.
- **PowerShell 7 on every platform.** Every script needs PowerShell 7.2 or later (`#Requires -Version 7.2`), on Windows, macOS and Linux alike. Windows PowerShell 5.1 isn't supported. CI runs the scripts' offline tests on Linux. The README says so, with the install link.
- **The exception, until issue 55: the state storage.** Terraform's remote state needs a storage account that exists before `terraform init`. Today `bootstrap-state.ps1` creates it with the Azure CLI: the resource group, the storage account, its blob settings, the container and the signed-in user's data role. It moves to a small Terraform configuration in `infra/bootstrap`, with local state that git ignores, and the script becomes a thin wrapper around the guard. That's done after the first Azure session, so the session runs on the path that has been tested.
- **Outside this rule: Entra ID.** App registrations, service principals, client secrets, app role assignments, redirect URIs and the federated credential are Entra ID objects, not Azure resources. They stay in `infra/entra` for now. Whether they move to Terraform is a separate decision. Issue 55 lists what bears on it.
- **Evidence isn't a resource.** The runbook's policy check tries to create a storage account, which the policy must refuse. If it were created, it would be deleted at once.

## Consequences

- A destroy removes every Azure resource the workload has, and the leftovers check only has to look for soft-deleted ones. Once issue 55 is done, the state storage is in Terraform too, in its own local state.
- In review, a script that creates, changes or deletes an Azure resource breaks this rule, unless it is running a job, writing data, collecting evidence or cleaning up.
- People on macOS and Linux must install PowerShell 7 before they can deploy, set up Entra ID or run the doctor.
- Until issue 55, the state storage is the one Azure resource that Terraform doesn't know about. `leftovers.ps1` lists it as kept, and `bootstrap-state.ps1 -Remove` deletes it.
