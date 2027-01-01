# AI governance

This page maps the repository against seven layers of AI governance: policy, data, model, access, monitoring, human oversight and audit. Each control is **covered**, **partly covered** or **not covered**, and each statement links its evidence. A control with no evidence is marked not covered. Gaps without an issue of their own are listed at the [end of the page](#gaps-for-a-governance-stage) and tracked in [issue 81](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/81).

This is not an assessment against any standard, and not a certification. For detail, see the [security page](security.md), the [production readiness page](production-readiness.md) and the [claims page](claims.md).

## Summary

| Layer | Status | Main gap |
|---|---|---|
| [Policy](#policy) | Partly covered | One maintainer, so no independent review. No acceptable use policy, intended use or incident process |
| [Data](#data) | Partly covered | No classification, no per-user row filtering, and users can't export or delete their data |
| [Model](#model) | Partly covered | The Azure models have never been evaluated. Known wrong answers. No bias or fairness evaluation |
| [Access](#access) | Partly covered | No per-user row filtering or private networking. Managed identity has never run on Azure |
| [Monitoring](#monitoring) | Partly covered | Nothing monitors answer quality in production, and users have no way to give feedback |
| [Human oversight](#human-oversight) | Partly covered | No way to flag an answer, and the verifier is off by default |
| [Audit](#audit) | Partly covered | Logs are kept for 30 days. Model inputs and outputs are not recorded, on purpose |

## Policy

| Control | Status | Evidence |
|---|---|---|
| Rules for Azure resources, enforced at deployment | Partly covered | An Azure Policy initiative denies missing tags, other regions, keys and public blob access ([policy](../infra/policy/main.tf), [CAF alignment](caf-alignment.md#policy)). It is assigned to the resource group, not a management group, and is validated in CI but has never been deployed |
| How changes reach `main` | Covered | The "Protect main" ruleset blocks deletion and force pushes, and requires a pull request and eight checks: Build and test, Infrastructure, Secret scan, Dependency review, CodeQL for C# and for Actions, the Evaluation gate and Documentation voice. Only squash merges are allowed. Read from the repository's rulesets on 10 December 2026 |
| Review of each change | Partly covered | The repository has one maintainer, who is the only code owner ([CODEOWNERS](../.github/CODEOWNERS)). The "Code owner review" ruleset lets the repository's admin role bypass it on pull requests, and the maintainer merges with that bypass. So no second person reviews a change. Copilot's automated reviewer comments on pull requests. It is not a human approval, and it doesn't count as one |
| Rules for contributors | Covered | [CONTRIBUTING.md](../CONTRIBUTING.md): the build, format and test commands, the prompt change process, decision records, and the neutral voice, which CI checks |
| Accountability | Partly covered | The only statements of ownership are [CODEOWNERS](../.github/CODEOWNERS) and [SECURITY.md](../SECURITY.md). Not covered: named roles for whoever operates the system in production |
| Incident process for a harmful or wrong answer | Not covered | SECURITY.md covers reporting a vulnerability. Nothing covers reporting, triaging or responding to a harmful or wrong answer |
| Acceptable use policy for the app's users | Not covered | None in the repository or on the page |
| Intended use and out-of-scope uses | Not covered | The page's default description says that answers come only from a fictional company's sample documents and data ([`Branding.cs`](../src/Web/Branding.cs)). No document states the intended use, the users, or the uses that are out of scope |
| AI impact assessment | Not covered | None in the repository |

## Data

| Control | Status | Evidence |
|---|---|---|
| Minimisation | Covered | Data API builder reads four views without contact details ([views](../src/DatabaseMigrator/Scripts/0002-views.sql), [test](../tests/DataTests/DataToolTests.cs)). Tool arguments, rows and prompt text stay out of traces ([test](../tests/IntegrationTests/PromptTelemetryTests.cs)) |
| Retention | Partly covered | Cosmos DB items expire: each conversation turn 24 hours after it is written, checkpoints after 1 hour, token counts after 48 hours ([Cosmos module](../infra/terraform/modules/cosmos/main.tf)). Logs are kept for 30 days. The production readiness page lists every store ([data](production-readiness.md#data)) |
| Data sent to the model as data, not instructions | Covered | Rows and passages reach the model as delimited JSON, and each is checked by the content guard first ([security page, LLM01](security.md#llm012026-prompt-injection)) |
| Integrity of the knowledge base | Partly covered | Changed documents are indexed again and deleted ones removed ([test](../tests/UnitTests/IndexingUseCaseTests.cs)). Anyone who can write to the storage container can change what the app says ([security page, LLM05](security.md#llm052026-data-and-model-poisoning)) |
| Classification | Not covered | Microsoft Purview is described, not deployed ([security page](security.md#data-governance), [issue 78](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/78)) |
| A user's rights over their data | Not covered | No export or deletion of a user's data ([issue 78](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/78)) |
| Rows filtered per user | Not covered | Every user with `Chat.DocumentsAndData` can ask about every customer's rows ([issue 65](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/65)) |
| Data residency | Partly covered | The policy initiative allows only the region the deployment is made in, set by `location` in `infra/entra/tenant.local.json` (`uksouth` by default), and data at rest stays there. It has never been deployed. The Azure models are Global Standard deployments, so prompts may be processed in any geography where the model is deployed ([models in Azure](production-readiness.md#models-in-azure)) |
| Sample data | Covered | The documents and rows are synthetic ([`samples`](../samples)) |

## Model

| Control | Status | Evidence |
|---|---|---|
| Model choice recorded | Covered | Decisions [12](adr/0012-local-model-profiles.md) (local models), [16](adr/0016-tool-calling-model.md) (tool-calling model), [20](adr/0020-default-chat-path.md) (default chat path) and [27](adr/0027-deployment-and-region.md) (Azure models and region) |
| Versions pinned | Covered | The evaluation gate pins the Ollama image and each model by digest ([`gate-baseline.json`](../tests/EvaluationTests/gate-baseline.json)). The guard's classifier is pinned to one revision, with a hash for each file ([decision 22](adr/0022-content-safety.md)). In Azure, [`modules/foundry/main.tf`](../infra/terraform/modules/foundry/main.tf) sets `version_upgrade_option = "OnceCurrentVersionExpired"`, with the comment "The version stays as tested until Microsoft retires it." |
| Prompts under change control | Covered | Prompts are versioned files, checked at start-up. Traces record each prompt's name and version ([prompt engineering](prompt-engineering.md#add-or-change-a-prompt), [test](../tests/UnitTests/PromptProviderTests.cs)) |
| Evaluation before a change merges | Covered | The evaluation gate asks four sets on every pull request that changes prompts or code. Its baseline changes only in a pull request of its own ([decision 23](adr/0023-evaluation-gate.md)). The [evaluation page](evaluation.md) is written only from saved runs |
| Evaluation coverage | Partly covered | The Azure models have never been evaluated. Eight tests need a local Ollama and never run in CI, and two of them fail with `llama3.2:3b` ([issue 77](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/77)). Harder set checks, version 2, are [issue 38](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/38) |
| Known faults | Partly covered | Tracked in issues [36](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/36), [37](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/37), [72](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/72) and [77](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/77) |
| Third-party terms | Partly covered | Licences and terms of the models, packages, images and tools are on the production readiness page ([licences](production-readiness.md#dependency-licences)). Three are marked not verified there: the Cosmos DB emulator's licence, the licences of the PostgreSQL server and base operating system in the `pgvector` image, and the licences of the transitive packages not named in `Directory.Packages.props` |
| Bias and fairness evaluation | Not covered | No evaluation set or test measures it |

## Access

| Control | Status | Evidence |
|---|---|---|
| Sign-in and roles | Covered | Entra ID, with two app roles. Tools are offered by role and each data tool checks the role again ([decision 21](adr/0021-sign-in-and-roles.md), [tests](../tests/IntegrationTests/AccessTests.cs)) |
| Least privilege between services | Covered | Each hop uses its own identity with one role, keys are off on every service, and every tool only reads ([security page](security.md#who-can-do-what)) |
| Managed identities in Azure | Partly covered | Built and validated, never run against Azure ([identity and access](production-readiness.md#identity-and-access)) |
| Secrets | Partly covered | Local client secrets last 30 days and are renewed by hand ([secrets](production-readiness.md#secrets-and-sign-in-state), [issue 78](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/78)) |
| Rows filtered per user | Not covered | [Issue 65](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/65) |
| Conditional Access and multi-factor authentication | Not covered | Tenant settings, not in the repository ([issue 78](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/78)) |
| Private networking | Not covered | [Issue 58](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/58) |

## Monitoring

| Control | Status | Evidence |
|---|---|---|
| Traces without content | Covered | Traces carry the prompt name and version, never the conversation ([test](../tests/IntegrationTests/PromptTelemetryTests.cs)) |
| Limits on use | Covered | Each user has a questions-a-minute limit and a daily token budget, shared by every API instance ([decision 26](adr/0026-limits-across-instances.md)). The gateway's limits are built, not run ([claims page](claims.md)) |
| Content checks | Partly covered | The local guard checks questions and retrieved text, and the page names each withheld source. Its limits differ by profile ([security page](security.md#the-content-guard-is-one-layer)). The Azure Content Safety adapter is unit-tested only |
| Alerts | Partly covered | The budget alert is the only alert rule ([issue 78](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/78)) |
| Answer quality in production | Not covered | Answers are evaluated only before a change merges. Nothing measures them in use, and nothing detects drift |
| User feedback | Not covered | The chat page has no way to rate, flag or report an answer ([`Home.razor`](../src/Web/Components/Pages/Home.razor)) |

## Human oversight

| Control | Status | Evidence |
|---|---|---|
| Sources shown for checking | Covered | Code checks each quote against its source. A statement with no matching quote is still shown, marked "No supporting quote found", and an answer whose sources couldn't be checked says so ([`Answer.razor`](../src/Web/Components/Answer.razor), [decision 11](adr/0011-quote-verified-citations.md)) |
| What the app did, shown | Covered | The page shows each tool, its arguments and the rows it returned, and on the multi-agent path each step ([tool calls](../src/Web/Components/ToolCalls.razor), [steps](../src/Web/Components/Steps.razor)) |
| Actions left to people | Covered | No tool writes, sends or deletes anything ([security page, LLM03](security.md#llm032026-excessive-agency)) |
| A warning that answers can be wrong | Covered | Under the question box: "Answers are written by AI and can be wrong. Check the sources." ([`Home.razor`](../src/Web/Components/Pages/Home.razor), line 100) |
| A statement that answers come from an AI model | Covered | The same line under the question box: "Answers are written by AI" ([`Home.razor`](../src/Web/Components/Pages/Home.razor), line 100). It isn't a branding setting, so a fork's branding doesn't change it, and a test checks it ([`WebPageTests`](../tests/IntegrationTests/WebPageTests.cs), `Says_under_the_question_box_that_answers_are_written_by_ai`) |
| A second check of the answer | Partly covered | The verifier is optional and off by default, and misses some errors ([decision 20](adr/0020-default-chat-path.md), [issue 36](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/36)) |
| Flagging, review and escalation | Not covered | No way to flag an answer, no review queue and no escalation path |

## Audit

| Control | Status | Evidence |
|---|---|---|
| Tool calls | Covered | Each tool call is logged with the user's id, the tool, the time, the count and the outcome, never arguments, rows or text ([`Audit.cs`](../src/Application/Tools/Audit.cs), [test](../tests/IntegrationTests/AccessTests.cs)) |
| Database and gateway | Partly covered | SQL audit events and API Management's requests go to Log Analytics ([SQL module](../infra/terraform/modules/sql/main.tf), [CAF alignment](caf-alignment.md#monitoring-and-cost)). Built and validated, never run against Azure |
| Sign-ins | Outside the repository | Sign-in logs are kept in the Entra tenant. Nothing in the repository reads or keeps them |
| Retention | Partly covered | Logs are kept for 30 days, with a daily cap ([CAF alignment](caf-alignment.md#monitoring-and-cost)). Not covered: long-term or tamper-evident retention |
| Model inputs and outputs | Not covered, on purpose | Prompts and answers are left out of logs and traces to protect personal data ([security page, LLM02](security.md#llm022026-sensitive-information-disclosure)). A conversation can't be reconstructed after it expires |
| Changes and decisions | Covered | Changes reach `main` only through pull requests, with their checks. Decisions are kept as [decision records](adr), and evaluation runs are saved in the repository ([results](../tests/EvaluationTests/results)) |

## Gaps for a governance stage

Gaps with an issue:
- per-user row filtering: [issue 65](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/65);
- private networking: [issue 58](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/58);
- known faults and evaluation coverage: issues [36](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/36), [37](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/37), [38](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/38), [72](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/72) and [77](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/77);
- classification, a user's rights over their data, secret rotation, Conditional Access and alerts: [issue 78](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/78).

Gaps with no issue of their own, tracked together in [issue 81](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/81):
1. An independent second reviewer for changes, prompts and models included.
2. Named roles for a production operator.
3. An incident process for a harmful or wrong answer.
4. An acceptable use policy for the app's users.
5. A written intended use, its users, and the uses that are out of scope.
6. An AI impact assessment.
7. A bias and fairness evaluation.
8. An evaluation of the Azure models.
9. Monitoring of answer quality in production, and drift detection.
10. A way for users to flag an answer, with a review queue and an escalation path.
11. Long-term, tamper-evident retention of the audit records.
12. Azure Policy assigned at management group level.
