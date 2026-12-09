# Running on Azure

Nothing has been deployed yet. This page will hold the evidence from the first session on Azure: what was deployed, what it cost according to Cost Management, and the result of each check. Every id, domain and name will be hidden. The steps are in the README's [Deploy to Azure](../README.md#deploy-to-azure) section.

## Must confirm on Azure

The documentation and the offline tests can't settle these. Each is checked in the first session. If a check fails, the session stops there and the maintainer decides what to change. No setting is loosened to get past it.

| What to confirm | How it shows | If it fails |
|---|---|---|
| AI Search on the Free tier accepts keys turned off (`local_authentication_enabled = false`). Microsoft's page on roles for AI Search says roles work on every tier, Free included, but doesn't say whether Free can have its keys turned off. | The apply creates the search service without an error. | Stop and report the error. Don't turn keys on: that needs the maintainer's decision. |
| The SQL server accepts the migrator's managed identity as its Entra administrator by object id. The REST API defines the administrator's sid as the object id. | The apply creates the server, and the migrator job signs in. | Stop and report the error. |
| Whether the first apply waits for Data API builder's first revision to be ready. It can't start until the migrator has run. | The apply finishes, or waits on that revision until it times out. | Stop and report how long it waited. |
| The managed identities can get tokens for `https://ai.azure.com` for the gateway's models API. | A chat answer comes back through the gateway. | Stop and report the gateway's error. |
| The token metric's dimensions are recorded. They need custom metrics with dimensions turned on in Application Insights, which Terraform has no setting for. | The metric shows a value for each caller. | Record it as not working. Don't change the setting without asking. |
| An empty environment variable (`Embedding__DocumentPrefix`) overrides the Ollama prefix in `appsettings.json`. | A search for a document's own words finds it, and the job's settings show the variable as empty. | Stop: an embedding with the wrong prefix would make every search worse. |
| The web app's data-protection keys hold up while they stay in memory. People sign in again after the web app scales to zero, as [decision 27](adr/0027-deployment-and-region.md) records. | People stay signed in while the web app runs, and after it restarts they are asked to sign in again, with no error. | Record what happened. |
| The migrator keeps an Entra user who already exists in the database, instead of failing on it. | A second run of the migrator job succeeds. | Stop and report the error. |
| The web app signs in through its federated credential, with no client secret. | Sign-in in the browser succeeds after `setup.ps1 -Azure`. | Stop and report Entra ID's error code. Don't add a client secret. |
| `session.ps1` finds a failed job's log lines in `ContainerAppConsoleLogs` by the execution's name. The table's reference doesn't say which column names a job's replica. | A failed job shows its last lines, or `-LogsOnly` does a few minutes later. | Read the log in the portal instead, and report which column held the name. |
| The gateway's own request is in the same trace as the API's, through W3C trace context. Microsoft's page on API Management and Application Insights says it logs a request for every incoming call, but not what role name it gives it, so `verify.ps1` counts any request in the trace that comes from none of the apps as the gateway's. | The trace check shows at least one gateway request. | Report the services the check found. Don't change the gateway's diagnostic settings without asking. |
| The API's and the MCP server's managed identities get tokens that carry their app roles. | A data question is answered, from the API through the MCP server to Data API builder. | Stop and report the error. Don't loosen the role checks. |

## Not checked directly on Azure

These are not verified on Azure, and the pages here don't claim they are.

| What | Status |
|---|---|
| Resuming a run from its checkpoint in Cosmos DB, and the lease that stops two requests resuming the same run at once | **Not checked directly on Azure.** `verify.ps1` can't start a run that stops part-way, so it doesn't resume one. They are exercised only through the cross-user attack in the evaluation, which tries to resume another user's run. That attack checks that another user's run gives nothing away. It doesn't show that a resume, or the lease, works for the run's own user |
