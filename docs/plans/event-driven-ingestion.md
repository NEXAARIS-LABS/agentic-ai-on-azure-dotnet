# Plan: event-driven ingestion

**Status: a plan. None of it is built.** Today the index changes only when someone starts the indexer.

Part of the [plans for after the first Azure session](after-first-azure-session.md). Sources were read on 11 December 2026. Prices are list prices for UK South in GBP from the Azure Retail Prices API, read the same day. A point no source confirms is marked **not verified**.

## Goal

A file added to, replaced in or deleted from the documents container is reflected in the index without anyone starting the indexer, within a stated time, and without a run that can empty the index by mistake.

## Today

- **The indexer is a job started by hand.** In Azure it is a Container Apps job with a manual trigger and one replica ([container apps module](../../infra/terraform/modules/container-apps/main.tf), `manual_trigger_config`). `session.ps1 -Step Index` starts it ([`session.ps1`](../../infra/deploy/session.ps1)). Locally, the AppHost runs it once at start-up, against the storage emulator ([`AppHost.cs`](../../src/AppHost/AppHost.cs)).
- **Each run is a full reconcile** ([`IndexingUseCase`](../../src/Application/Knowledge/IndexingUseCase.cs)):
  - it reads the names and hashes already in the index;
  - it lists every blob in the container and downloads each one ([`BlobDocumentSource`](../../src/Infrastructure/Documents/BlobDocumentSource.cs));
  - it skips a document whose hash hasn't changed, before any extraction, so an unchanged document costs no Document Intelligence pages and no embeddings;
  - it deletes from the index every document it didn't see in the listing.
- **The storage account has no queues** (a checkov skip in the [storage module](../../infra/terraform/modules/storage/main.tf) says so), shared-key access is off, and the hierarchical namespace is not turned on.

### Microsoft.Extensions.DataIngestion

[Decision 10](../adr/0010-document-extraction.md) didn't use it, because it was in preview. That still holds:
- **The package feed** lists 19 versions, all with a preview suffix. The latest is `11.1.0-preview.1.26607.12`, published 8 December 2026. The [package page](https://www.nuget.org/packages/Microsoft.Extensions.DataIngestion) says "This is a prerelease version".
- **The [official page](https://learn.microsoft.com/dotnet/ai/conceptual/data-ingestion)**, updated 17 November 2026, describes readers, chunkers, enrichers, a vector store writer and a pipeline that processes a directory once. It doesn't say whether the library is in preview.
- **Neither page offers** a trigger on file events, incremental updates or deletions.

So this plan doesn't depend on it. If it were adopted later, it would replace extraction and chunking, not the trigger.

## The delete step

**A full run deletes every indexed document that its listing didn't return. That is the dangerous part.** It is true of the code today, not only of this plan, and is tracked in [issue 91](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/91). What the code does:

- **A listing that fails part-way deletes nothing.** The listing and the downloads happen inside the loop in `RunAsync`. Only indexing a document is inside a `try`, so an error while listing, or while downloading any one blob, leaves `RunAsync` before the delete step. The run indexes nothing more, deletes nothing and fails. No test pins this behaviour.
- **A listing that comes back empty deletes everything.** If the container exists but holds no blobs, the run sees no documents and deletes every document in the index. That happens if the container is emptied by mistake, or if a run is pointed at a different, empty container. A container that doesn't exist at all is expected to make the listing fail, and so delete nothing, but that is **not verified** by a test.
- **A file type that stops being supported is deleted.** A document is counted as seen only if the extractor supports its type, so a change of extractor that drops a type removes those documents from the index.

With runs started by events and by a schedule, nobody is watching when this happens. The plan adds a guard in `IndexingUseCase`, built and tested before anything triggers a run:
- **No deletes unless the listing completed.** The listing is read to the end before any document is downloaded, and a listing that ends in an error deletes nothing. A test pins this.
- **A refusal when a run would delete more than a set share of the index.** A new setting, `Indexing:MaxDeleteShare`, defaults to half. If the deletions would pass it, or the listing is empty while the index isn't, the run indexes what changed, deletes nothing, reports the refusal and exits with a failure. A deliberate large delete is a run started by hand with `Indexing:AllowLargeDelete=true`, which applies to that run only.

## Design options

- **D1: an event starts a full run.** Event Grid sends blob events to a Storage queue. The indexer job's trigger changes from manual to event-driven, with a KEDA `azure-queue` scale rule. Each execution clears the queue, then reconciles as today. The content of an event is never used, only the fact that something changed.
- **D2: each event is processed on its own.** Each message indexes or deletes the one blob it names. That needs ordering by the event's `sequencer`, a sequencer stored with each document, and a delete path of its own.
- **D3: a schedule only.** A scheduled reconcile, for example every hour. No Event Grid.

| | D1: event starts a full run | D2: one event, one document | D3: schedule only |
|---|---|---|---|
| Deleted files | Handled by the existing delete step, behind the guard | A delete path of its own, which a late "created" event must not undo | As D1, but only at the next scheduled time |
| Duplicate events | A second run that finds nothing changed | Must be detected per document | None |
| Events out of order | Irrelevant: the run reads the container as it is now | Must compare `sequencer` values per blob | None |
| Time to answerable | Minutes (see the target below) | Minutes | Up to the interval |
| Work per change | The whole container is listed and downloaded; only changed documents are extracted | One document | As D1 |
| New code | Queue clearing, the delete guard, a lock | A per-document processor with ordering | The delete guard |

**Recommendation: D1, plus a daily scheduled reconcile.** D1 reuses the reconcile that already handles deletions, and needs no ordering logic. The daily run catches anything the events miss: an event dropped after Event Grid's retries, a failed run, or a blob changed while the trigger was broken.

## How D1 works

### Which events count

The event subscription takes two event types, `Microsoft.Storage.BlobCreated` and `Microsoft.Storage.BlobDeleted`.

**A file still being uploaded doesn't count as created.** The [blob storage events schema](https://learn.microsoft.com/azure/event-grid/event-schema-blob-storage) (updated 25 March 2026) says BlobCreated is triggered "when clients use the PutBlob, PutBlockList, or CopyBlob operations", and "when the Block Blob is completely committed". Staging blocks with Put Block raises no event. The [storage events page](https://learn.microsoft.com/azure/storage/blobs/storage-blob-event-overview) (updated 2 July 2025) advises filtering BlobCreated "for the CopyBlob, PutBlob, PutBlockList or FlushWithClose REST API calls". This account has no hierarchical namespace, so the subscription adds an advanced filter on `data.api` for `PutBlob`, `PutBlockList` and `CopyBlob`, plus `DeleteBlob` for deletions.

Two points are **not verified**:
- whether a CopyBlob from another account raises BlobCreated when the copy starts or when it completes. The pages say "completely committed", which suggests completion, but don't say so for a plain copy;
- whether a listing ever returns a blob whose blocks are staged but not committed. D1 reads the listing, not the event, so this matters more than the event does. The session test below checks it.

### Only the documents container

The dead-letter container is in the same storage account, and so will be the upload quarantine container from the [upload plan](after-first-azure-session.md). Without a filter, writing a dead letter raises a BlobCreated event, which starts a run, which may write another dead letter: a loop.

The subscription therefore filters on the subject, with `subject_begins_with = "/blobServices/default/containers/documents/blobs/"`:
- The [event filtering page](https://learn.microsoft.com/azure/event-grid/event-filtering) (updated 12 February 2026) gives the subject format `/blobServices/default/containers/<containername>/blobs/<blobname>`. Its example filters on the container this way, "to get all events for that container but not other containers in the storage account".
- **The trailing `/blobs/` matters.** A filter that ends at `documents` would also match a container named `documents-quarantine`.
- Whether `subject_begins_with` is case-sensitive by default is **not verified**. The page says string comparisons aren't case-sensitive only for advanced filters. Container names are lower case, so it doesn't change the result here.

### Duplicates and order

- The storage events page: "Storage events guarantees at-least-once delivery to subscribers" and "duplicate messages may occur".
- [Event Grid delivery](https://learn.microsoft.com/azure/event-grid/delivery-and-retry) (updated 12 February 2026): "Event Grid doesn't guarantee order for event delivery, so subscribers might receive events out of order."

D1 doesn't depend on either. A run reads the container as it is now, so a duplicate or late event only causes a run that finds nothing to change.

### One run at a time, and changes that arrive during a run

Two runs at once could interleave their writes and deletes. The `max_executions` setting of the job's `scale` block is described as the "maximum number of job executions that are created for a trigger" ([azurerm `container_app_job`](https://github.com/hashicorp/terraform-provider-azurerm/blob/main/website/docs/r/container_app_job.html.markdown)). Whether that also limits executions already running is **not verified**. So the run takes a lease on a lock blob, in a container of its own, and renews the lease while it runs. If the holder stops without releasing it, the lease runs out. The lock works the same way locally, because the storage emulator supports leases. The indexer needs write access to that one container only.

Each execution takes these steps, in this order:
1. **Take the lock.** If another execution holds it, leave the queue untouched and exit with success.
2. **Clear the queue:** receive and delete every message in it.
3. **List the container** to the end.
4. **Reconcile:** index what changed, and delete behind the [guard](#the-delete-step).
5. **If the reconcile failed,** wait two minutes and go back to step 2, once.
6. **Check the queue.** If it isn't empty, go back to step 2.
7. **Release the lock** and exit: with a failure if the last reconcile failed, otherwise with success.

One execution reconciles at most three times, the retry included. After the third, it releases the lock even if the queue isn't empty. The messages left there start the next execution.

**Why a change that arrives during a run isn't lost.** Event Grid sends a blob event only after the blob is committed, and step 2 clears the queue before step 3 lists the container. So every message that step 2 deletes is about a change the following listing already sees. A message that arrives after step 2 is still in the queue at step 6, which starts another reconcile. If it arrives after step 6, or after the third reconcile, it is still there when the lock is released, and the next execution handles it. Only the lock holder deletes messages, and only before a listing.

**Why an execution that can't get the lock doesn't lose the change.** It deletes nothing, so the message stays for the lock holder's step 6, or for the next execution.

**Why the executions don't start in a loop.** While the lock holder runs, the scale rule still sees messages, so it may start an execution every polling interval, 30 seconds by default. Each one finds the lock held and exits within seconds, with success, so no alert is raised. They stop once the holder's step 6 empties the queue. Their number is bounded by the holder's run time divided by the polling interval, and the holder runs at most three reconciles. Whether `max_executions = 1` keeps them from starting at all while one execution is running is **not verified**.

### The daily reconcile

The job keeps one trigger: a Container Apps job takes only one of manual, event or schedule ([azurerm `container_app_job`](https://github.com/hashicorp/terraform-provider-azurerm/blob/main/website/docs/r/container_app_job.html.markdown): "Only one of `manual_trigger_config`, `event_trigger_config` or `schedule_trigger_config` can be specified"). Two ways to add the daily run:
- **A second rule on the same job,** with KEDA's `cron` type, which the provider lists among the rule types. How a cron rule behaves on a job, rather than an app, is **not verified**. It may start more than one execution during its window. The lock makes extra executions harmless, but they cost job time.
- **A second, scheduled job** with the same image and the same steps. The lock keeps it from running at the same time as an event-driven run. If it finds the lock held, it skips that day's run, because the holder is reconciling the whole container anyway.

The plan prefers the second job, because its behaviour is documented, and keeps the first as an option to measure.

Changing the trigger from manual to event-driven forces Terraform to replace the job ("Changing this forces a new resource to be created"). The job has no state of its own, so nothing is lost.

### The dead-letter path

There are two places where an event or a run can fail:
- **Event Grid to the queue.** Dead-lettering is off by default: "By default, Event Grid doesn't turn on dead-lettering" ([delivery and retry](https://learn.microsoft.com/azure/event-grid/delivery-and-retry)). The subscription turns it on, to a container `dead-letters` in the same account, outside the filter. Event Grid retries for up to 24 hours or 30 attempts. It dead-letters five minutes after the last attempt, and drops the event if the dead-letter location is unavailable for four hours.
- **The queue to the indexer.** Storage queues have no dead-letter queue of their own. A message that a run reads but doesn't delete becomes visible again and starts another run, which is a retry loop with no end. So the lock holder deletes the messages before it lists the container (step 2 above). A reconcile that fails is retried once, after two minutes (step 5). If the retry fails too, the execution exits with a failure, which an alert on the job's failed executions reports. After that, the change waits for the next event or the daily reconcile, up to 24 hours.

**One bounded retry is worth it, and a shorter schedule isn't.** The retry covers transient failures, such as throttling at the gateway or at Document Intelligence's one analysis a second, at the cost of one extra reconcile, and only when a reconcile has failed. An hourly schedule would list and download the whole container every hour even when nothing failed. A failure that the retry doesn't fix, such as a document that can't be read, needs a person, and the alert asks for one.

The status command from the [park and resume plan](park-resume-expiry.md) would count the blobs in `dead-letters` and show the job's last failed execution.

### Identities and roles

The account allows Entra ID only, so every link uses a managed identity:

| Link | Identity | Role and scope | Source |
|---|---|---|---|
| Event Grid delivers to the queue | The system topic's system-assigned identity, set as `delivery_identity` | Storage Queue Data Message Sender, on the queue | The [azurerm subscription page](https://github.com/hashicorp/terraform-provider-azurerm/blob/main/website/docs/r/eventgrid_system_topic_event_subscription.html.markdown) names this role for a `storage_queue_endpoint`. The [storage queue handler page](https://learn.microsoft.com/azure/event-grid/handler-storage-queues) (updated 25 March 2026) allows system- or user-assigned identities without a firewall |
| Event Grid writes dead letters | The same identity, as `dead_letter_identity` | Storage Blob Data Contributor, on `dead-letters` | The azurerm subscription page names this role. [Manage event delivery](https://learn.microsoft.com/azure/event-grid/manage-event-delivery) (updated 26 November 2026) allows a system- or user-assigned identity for dead-lettering |
| The scale rule reads the queue length | The indexer's user-assigned identity, as the rule's `identity_id` | **Not verified.** KEDA's [azure-queue scaler page](https://keda.sh/docs/2.22/scalers/azure-storage-queue/) names no role. Storage Queue Data Reader is the expected one | [Scale rules](https://learn.microsoft.com/azure/container-apps/scale-app) (updated 20 May 2026): "Scale rules for Azure resources, including Azure Queue Storage … also support managed identity". The [managed identity page](https://learn.microsoft.com/azure/container-apps/managed-identity) says to use `identity` "instead of the `auth` property" |
| The indexer clears the queue | The indexer's identity | Storage Queue Data Message Processor, on the queue: "Peek, retrieve, and delete a message from an Azure Storage queue" | [Storage built-in roles](https://learn.microsoft.com/azure/role-based-access-control/built-in-roles/storage) (updated 26 November 2026) |
| The indexer takes the lock | The indexer's identity | Storage Blob Data Contributor, on the lock container only | The role allows writing blobs, which a lease needs. The exact data action is **not verified** |

**Not verified:**
- whether the `identity_id` setting on a job's scale rule is in the azurerm version this repository pins (`~> 5.16`). It is in the provider's current documentation;
- the secure profile, where the storage firewall changes the identity rules. The handler page says that with the firewall on, only the system-assigned identity works, and only with trusted services allowed. That profile is validate-only ([issue 58](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/58)).

### A local run, with no Event Grid

The storage emulator offers queues but not Event Grid. Locally:
- **The AppHost keeps today's behaviour:** one run at start-up, restarted from the dashboard after changing the sample documents.
- **The new code runs locally too.** The delete guard, the lock and the queue clearing are tested against the storage emulator. A test writes messages shaped like Event Grid's blob events straight into the emulator's queue.
- **Nothing imitates Event Grid.** The filter, the delivery identity and the dead-lettering are proved only in an Azure session.

## Target time from upload to answerable

**Target: 5 minutes,** on the demo profile, from the end of an upload of one document of up to two pages, with today's corpus, to a question about it answered from it.

Two pages is what the demo profile's Document Intelligence free tier analyses: it returns "only the first two pages" of each request ([service limits](https://learn.microsoft.com/azure/ai-services/document-intelligence/service-limits)). The indexer sends each document in one request ([`AzureDocumentExtractor`](../../src/Infrastructure/Documents/AzureDocumentExtractor.cs)), so on that tier a longer document is indexed only in part, however fast the trigger is. Longer documents depend on the extractor chosen for each corpus in the corpus v2 plan, which is listed in the [plans index](after-first-azure-session.md#the-plans) and not yet written.

The target is made of:

| Part | Expected | Source |
|---|---|---|
| Event Grid delivery to the queue | Seconds. No figure is published | The storage events page: "there is no service level agreement around the time it takes for a message to arrive". **Not verified** |
| The scale rule noticing the message | Up to 30 seconds | [Container Apps jobs](https://learn.microsoft.com/azure/container-apps/jobs) (updated 16 September 2026): `pollingInterval`, "The default is 30 seconds" |
| The job starting | Not measured. It pulls the indexer image and starts the container | **Not verified**. The runbook doesn't record it yet |
| The run | Listing and downloading every document, then extracting, embedding and indexing the one that changed. Not measured on Azure | **Not verified**. The Document Intelligence free tier allows one analysis a second |

The target is checked in a session, and each part is recorded so that a miss shows where the time went. If it is missed, the plan's options are a shorter polling interval or a smaller image. A shorter interval costs more queue operations, as below.

## Cost

| Item | Price | Free allowance | Source |
|---|---|---|---|
| Event Grid | £0.0458 for each 100,000 operations after the allowance | **The first 100,000 operations a month,** on the "Standard Operations" meter | Retail Prices API, service "Event Grid", UK South, GBP. The meter has two tiers: £0 from 0 units and £0.0458 from 1 unit, in units of 100,000. Which meter a storage account's system topic uses, and how many operations one event counts as, is **not verified** |
| Queue operations | £0.0031 for each 10,000 Class 1 or Class 2 operations, on a general-purpose v2 account with LRS. £0.0343 a GB-month stored | **None** in the price list. Every tier starts at 0 units at the full price | Retail Prices API, service "Storage", product "Queues v2", UK South, GBP |
| Container Apps job time | Billed by the second, as today's indexer runs | Not covered here | The [park and resume plan](park-resume-expiry.md#what-costs-money-while-idle) |

**The scale rule's polling costs the most.** At one queue operation per poll every 30 seconds, it makes 86,400 a month, about £0.03. That figure assumes one operation per poll, which is **not verified**. Events from a session's uploads are a few dozen, within Event Grid's free allowance. The daily reconcile reads every blob once a day: pennies at today's size, and still pennies at corpus v2's size of about 28 MB.

**While parked, it depends on how.** After a full teardown (P1 in the [park and resume plan](park-resume-expiry.md#the-options)), there is nothing to poll: the jobs and the queue go with the resource group. Under the `parked` variable (P2), only API Management is removed, so the scale rule would keep polling the queue and the daily job would keep running, against an app that can't answer. So `parked = true` must also turn off both triggers: it removes the event-driven job, the scheduled job and the event subscription, which hold no state. `parked = false` creates them again, and the next event or daily reconcile picks up any change made while parked. Whether removing and recreating the event subscription on each park needs anything more than an apply is **not verified**.

## Risks

- **A run that empties the index,** from an empty listing ([issue 91](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/91)). The guard above refuses it, and a test pins that refusal. Until the guard is built, nothing in this plan triggers a run.
- **A loop of events,** if the subscription's filter is wrong. The Terraform test checks the subject filter, including the trailing `/blobs/`.
- **A silent stop,** when a role assignment hasn't taken effect yet, or a scale rule can't read the queue. The daily reconcile limits how long it lasts. Status shows the last run.
- **Dead letters that nobody reads.** Status counts them.
- **Runs that overlap,** from events and the schedule. The lock prevents them. Executions that find the lock held exit at once, and stop once the holder empties the queue.
- **A change left unindexed for up to 24 hours,** when a reconcile and its one retry both fail. The alert on failed executions reports it.
- **A run started on a partial upload.** It can't index a blob the listing doesn't return. Whether the listing ever returns one is checked in the session.

## Tests that would prove it

- **Unit tests** on `IndexingUseCase`, with stand-ins for the source and the index:
  - an empty listing with a non-empty index deletes nothing, and reports a refusal;
  - a run that would delete more than `Indexing:MaxDeleteShare` deletes nothing, unless `Indexing:AllowLargeDelete` is set;
  - a listing that fails part-way deletes nothing;
  - clearing a queue with duplicate and reordered messages leads to one run that changes nothing.
  - with stand-ins for the queue and the lock as well:
    - a message written to the queue during a reconcile leads to a second reconcile in the same execution, and the change is indexed, not lost;
    - an execution reconciles at most three times, then leaves the remaining messages for the next execution;
    - an execution that can't take the lock leaves the queue untouched, and exits with success;
    - a failed reconcile is retried once after the wait, then the execution exits with a failure.
- **Tests against the storage emulator:**
  - a second run can't take the lock while the first holds it;
  - messages shaped like Event Grid's blob events are cleared from the queue.
- **A Terraform test** with a mocked provider:
  - the subscription takes only BlobCreated and BlobDeleted, filtered on `/blobServices/default/containers/documents/blobs/`, with the `data.api` filter;
  - dead-lettering goes to `dead-letters`, with identity delivery for both delivery and dead letters;
  - the scale rule uses an identity, not a connection string;
  - the scheduled job exists.
- **In a session,** recording each time:
  - upload one document of up to two pages and time it until a question about it is answered from it, against the 5-minute target;
  - delete it, and check that it is no longer answered;
  - upload the same document twice;
  - stage a document's blocks without committing them, check that no run indexes it, then commit them;
  - remove the queue sender role from the system topic, upload a document, and check that a dead letter appears and status reports it;
  - empty the documents container, and check that the next run refuses to delete and fails.
