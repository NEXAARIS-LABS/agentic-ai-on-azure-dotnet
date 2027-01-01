# Recorded answers for the offline tests

Answers from Azure that the stand-ins in `Test-DeployScripts.ps1` give back, so the tests reach no subscription.

- `sql-capabilities-*.json`: `GET /subscriptions/{id}/providers/Microsoft.Sql/locations/{region}/capabilities?api-version=2023-08-01`, as recorded for one subscription after the session of 16 December 2026 (see [docs/azure-run.md](../../../../docs/azure-run.md)). Only the fields the preflight reads are kept: the region's `name`, its `status` and its `reason`. The version lists are emptied, and each reason ends where the record of the session ends it.
  - `sql-capabilities-available.json`: Sweden Central, where the subscription may create a server.
  - `sql-capabilities-visible-subscriptions-restricted.json`: UK South and UK West.
  - `sql-capabilities-visible-provisioning-restricted.json`: North Europe and West Europe.

A failed call needs no file: the Azure CLI stand-in fails it, as `az rest` does when Azure refuses the request.
