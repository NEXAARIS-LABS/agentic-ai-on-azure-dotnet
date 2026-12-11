# Troubleshooting

The problems people have actually hit while running this app on their own computers and deploying it, each with what you see, the cause, how to confirm it and the fix. Every fix is a command you run. Examples use placeholders such as `<your-tenant-id>`, never real ids.

Contents:
1. [Before you ask for help](#before-you-ask-for-help)
2. [Tools and PATH](#tools-and-path)
3. [Docker](#docker)
4. [The app on your computer](#the-app-on-your-computer)
5. [Pasting commands into a terminal](#pasting-commands-into-a-terminal)
6. [Git and GitHub](#git-and-github)
7. [Entra ID and Azure sign-in](#entra-id-and-azure-sign-in)
8. [Tests and evaluations](#tests-and-evaluations)

## Before you ask for help

1. **Run the doctor** from the repository's folder. It checks the tools, Docker, memory, disk and ports, and prints PASS, WARN or FAIL with what to do. It prints no ids, secrets or user names, so its output is safe to share.

   ```powershell
   pwsh infra/doctor.ps1          # add -Entra if the problem is with signing in
   ```

2. **Look at the Aspire dashboard** while the app runs: the link the terminal prints, `http://localhost:15300/login?t=...`. On **Resources**, find any resource that isn't Running and healthy, and open its **Console logs**. [The Aspire dashboard](getting-started.md#the-aspire-dashboard) explains each page.

3. **Gather this**, and paste text rather than describing it:
   - the command you ran, and the error exactly as it appeared;
   - the doctor's output;
   - the last log lines of the resource that failed, from the dashboard;
   - what you are running:

     ```powershell
     git branch --show-current; git log -1 --oneline; git status --short
     dotnet --version; docker --version
     ```

4. **Leave these out of anything you share.** `az login`, `az account show` and `az account list` print your tenant id, subscription ids and user name. So do `infra/entra/tenant.local.json`, the AppHost's user-secrets and the dashboard's login link, whose `t=` part works like a password. The repository's scripts hide ids in what they print; the Azure CLI doesn't.

## Tools and PATH

### A tool is installed but "not recognised"

**What you see,** in PowerShell, for `git`, `docker`, `wsl` or another tool that is installed:

```text
git: The term 'git' is not recognized as a name of a cmdlet, function, script file, or executable program.
```

In Command Prompt: `'git' is not recognized as an internal or external command, operable program or batch file.` It can happen in some windows and not others, or start after an install that changed `PATH`.

**Cause.** Windows finds a program through `PATH`: the machine's list of folders, then the user's. Either the tool's folder isn't on it, or `PATH` has grown so long that some programs get a damaged copy. On one computer the machine `PATH` had grown to 146 entries, only 51 of them unique: installers and scripts had added the same folders again and again. Some terminals then started without folders that were in the registry. A common way `PATH` grows is a script that writes the combined `PATH` of a window back into the user's `PATH`, which repeats every machine entry there.

**Confirm.** Measure both, without changing anything. Windows only:

```powershell
pwsh infra/tools/Repair-WindowsPath.ps1
```

It prints, for the machine and the user `PATH`: the entries, how many are unique, the empty ones, the user entries that repeat a machine entry, the folders that no longer exist, those on drives that aren't connected, and the length in characters. It also prints how many entries this window's own `PATH` has, then what a repair would remove and why. Compare a new window's count with an old one's:

```powershell
($env:Path -split ';' | Where-Object { $_ }).Count
```

If the tool's folder isn't on `PATH` at all, [step 1 of getting started](getting-started.md#when-a-tool-is-installed-but-not-recognised) lists the usual folders.

**Fix.** `Repair-WindowsPath.ps1` removes empty entries, duplicates, user entries that repeat a machine entry, and folders that no longer exist. It keeps entries on drives that aren't connected, on network shares and on mapped network drives, entries naming a variable that has changed since the window opened, and folders it isn't allowed to check. It keeps each entry as written, `%VARIABLES%` included.

1. Open PowerShell 7 with **Run as administrator**, and go to the repository's folder.
2. Run the repair. It backs up both `PATH`s to dated files in `Documents\PATH backups` first, refuses if the result fails a sanity check (such as System32 missing), and prints the command that puts both back:

   ```powershell
   pwsh infra/tools/Repair-WindowsPath.ps1 -Apply
   ```

3. **Restart every program that should see the new `PATH`.** Open programs, terminals and editors such as VS Code included, keep the `PATH` they started with. Signing out of Windows and back in restarts them all.
4. Check, in a new terminal:

   ```powershell
   pwsh infra/doctor.ps1
   ```

To undo, run the `-Restore` command the repair printed, from an administrator window. A PATH that didn't exist when the backup was made is deleted.

### `wsl` isn't recognised, but `wsl.exe` works

**What you see.**

```text
wsl: The term 'C:\Windows\SysNative\wsl.exe' is not recognized as a name of a cmdlet, function, script file, or executable program.
```

**Cause.** A PowerShell profile defines `wsl` as an alias for `C:\Windows\SysNative\wsl.exe`. `SysNative` exists only for 32-bit programs on 64-bit Windows, so PowerShell 7, a 64-bit program, can't find it. `wsl.exe` bypasses the alias.

**Confirm.** The first command shows an alias; the second names the profile and line that sets it:

```powershell
Get-Command wsl | Format-List CommandType, Definition
Select-String -Path $PROFILE.CurrentUserAllHosts, $PROFILE.CurrentUserCurrentHost, $PROFILE.AllUsersAllHosts, $PROFILE.AllUsersCurrentHost -Pattern 'SysNative' -ErrorAction SilentlyContinue
```

**Fix.** Remove the alias from this window, then remove the line from each profile the second command named. Each profile is backed up first. A profile for all users needs an administrator window.

```powershell
Remove-Item Alias:wsl
$profiles = (Select-String -Path $PROFILE.CurrentUserAllHosts, $PROFILE.CurrentUserCurrentHost, $PROFILE.AllUsersAllHosts, $PROFILE.AllUsersCurrentHost -Pattern 'SysNative' -ErrorAction SilentlyContinue).Path | Sort-Object -Unique
foreach ($file in $profiles) { Copy-Item $file "$file.bak"; (Get-Content $file) | Where-Object { $_ -notmatch 'SysNative' } | Set-Content $file }
```

Then `wsl --status` works in a new window.

## Docker

### "cannot find the file specified" for `dockerDesktopLinuxEngine`

**What you see,** from `docker` commands, the doctor or the app:

```text
error during connect: ... open //./pipe/dockerDesktopLinuxEngine: The system cannot find the file specified.
```

**Cause.** Docker Desktop isn't running. The `docker` command is installed, but there is no engine for it to talk to.

**Confirm.**

```powershell
docker desktop status
```

**Fix.** Start it, and wait until Docker Desktop shows **Engine running** at the bottom left of its window:

```powershell
docker desktop start
pwsh infra/doctor.ps1
```

### `docker` commands hang

**What you see.** `docker info`, `docker ps` or `docker version` never return, and the app never starts its containers. The doctor prints:

```text
FAIL  Docker engine running          docker info didn't answer within 10 seconds. Docker is installed but its engine isn't responding: ...
```

**Cause.** Docker Desktop is open, but its engine has stopped responding. Every `docker` command waits for the engine, with no time limit of its own. The doctor gives each check 10 seconds, so it reports this instead of waiting too.

**Confirm.** The doctor's FAIL above. Stop any `docker` command left waiting with Ctrl+C.

**Fix,** one step at a time, running the doctor after each until it passes:

1. Restart Docker Desktop, and wait for **Engine running**:

   ```powershell
   docker desktop restart
   ```

2. If it still hangs, stop WSL, which runs Docker's engine, then start Docker Desktop again:

   ```powershell
   wsl.exe --shutdown
   docker desktop start
   ```

3. If it still hangs, restart the computer.

On Linux, restart the engine with `sudo systemctl restart docker`, then run the doctor again.

### The app's page stays loading, or never opens

**What you see.** `http://localhost:5300` or `https://localhost:5301` keeps loading or can't be reached, a while after `dotnet run --project src/AppHost` started.

**Cause.** The web app waits for the API, which waits for the models and the databases. One of them hasn't started.

**Confirm.** On the dashboard's **Resources** page, find the resource that is still Starting, Waiting or Unhealthy, and open its **Console logs**. **web** waits for whatever is named in its state.

**Fix.** Depends on the resource:
- None of the containers ever appears, and the AppHost's log says `Container runtime 'docker' could not be found`: Docker isn't on the `PATH` of the terminal that started the app. Fix `PATH` as [above](#a-tool-is-installed-but-not-recognised), stop the app with Ctrl+C, and start it again in a new terminal.
- The containers appear but stay Starting: see [the first start is slow](#the-first-start-is-slow) to tell slow from stuck.
- `https://localhost:5301` only: it opens only when the app was started with `--Auth:Mode=Entra`. Check the command line.

## The app on your computer

### The first start is slow

**What you see.** The first `dotnet run --project src/AppHost` takes many minutes before the page opens.

**Cause.** The first start downloads about 18 GB on the `small` profile, and about 37 GB with `local-gpu`: the Ollama image (9.3 GB), SQL Server (2.2 GB), the Cosmos DB emulator (1.6 GB), PostgreSQL, Data API builder and the storage emulator (1.9 GB together), the models (2.3 GB on `small`), and the content guard's classifier (0.75 GB). At 100 Mbit/s, 18 GB takes about 25 minutes. Then Ollama loads the models and the indexer reads the documents. [Disk, memory and downloads](getting-started.md#disk-memory-and-downloads) has the full list. Later starts reuse all of it.

**Confirm slow, not stuck.** It is still downloading if the disk Docker uses keeps growing and the dashboard's console logs keep changing:

```powershell
docker system df
docker ps --all --format 'table {{.Names}}\t{{.Status}}'
```

Run them a few minutes apart. It is stuck if nothing changes for 10 minutes, a container shows `Restarting` again and again, or these commands themselves don't return.

**Fix.** If it is slow, wait. If the commands don't return, see [`docker` commands hang](#docker-commands-hang). If a container keeps restarting, its console log on the dashboard says why. If a model download failed part way, start the app again: it carries on.

### The first answer takes a long time

**What you see.** The first question takes much longer than the next ones.

**Cause.** The models load on the first question. On the processor, an answer's text takes about 11 seconds.

**Confirm.** The second question is quicker.

**Fix.** Wait, or [use a graphics card](getting-started.md#3-model-profiles-and-ollama-modes).

### The browser warns about the certificate on 5301

**Cause.** The .NET developer certificate isn't trusted.

**Confirm.**

```powershell
dotnet dev-certs https --check --trust
```

**Fix.** Trust it, then restart the app:

```powershell
dotnet dev-certs https --trust
```

## Pasting commands into a terminal

### A pasted block fails at `else`, `elseif`, `catch` or `finally`

**What you see.**

```text
else: The term 'else' is not recognized as a name of a cmdlet, function, script file, or executable program.
```

**Cause.** A PowerShell console runs each statement as soon as it is complete. In a pasted block, `if (...) { ... }` on one line is complete, so it runs at once, and the `else` or `elseif` on the next line arrives on its own. The same happens to `catch` and `finally` after `try { ... }`.

**Confirm.** The error names `else`, `elseif`, `catch` or `finally`, and the line before it in the block ended with `}`.

**Fix.** Run anything longer than a line from a file. Copy the block, then save it from the clipboard, check what it contains, and run it:

```powershell
Get-Clipboard -Raw | Set-Content snippet.ps1
notepad snippet.ps1
pwsh -NoProfile -File ./snippet.ps1
```

The code blocks in this repository's docs keep `} else {` on one line, so they also paste safely.

## Git and GitHub

### `gh`: "unable to find git executable in PATH"

**What you see.**

```text
unable to find git executable in PATH; please install Git for Windows before retrying
```

**Cause.** The GitHub CLI runs Git for commands such as `gh pr checkout` and `gh repo clone`, and can't find it on `PATH`.

**Confirm.**

```powershell
Get-Command git
```

**Fix.** Put Git's folder on `PATH`: see [a tool is installed but "not recognised"](#a-tool-is-installed-but-not-recognised). For this window only:

```powershell
$env:Path += ';C:\Program Files\Git\cmd'
```

### GitHub won't merge a pull request

**What you see.** The pull request's merge box says **Merging is blocked**, with one or more reasons.

**Confirm** which, from the repository's folder, with the pull request's number:

```powershell
gh pr view <number> --json mergeStateStatus --jq .mergeStateStatus
gh pr checks <number>
```

**Cause and fix,** for each reason:
- **A required check is in progress or expected.** CI hasn't finished. Wait for it: `gh pr checks <number> --watch`. If a check failed, read its log with `gh run view <run-id> --log-failed`, fix the cause and push again.
- **"A conversation must be resolved before this pull request can be merged."** A review comment is still open. Reply to it, or change the code, then select **Resolve conversation** under it. This counts the open ones:

  ```powershell
  gh api graphql -F owner='{owner}' -F repo='{repo}' -F number=<number> -f query='query($owner: String!, $repo: String!, $number: Int!) { repository(owner: $owner, name: $repo) { pullRequest(number: $number) { reviewThreads(first: 100) { nodes { isResolved } } } } }' --jq '[.data.repository.pullRequest.reviewThreads.nodes[] | select(.isResolved | not)] | length'
  ```

- **"This branch has conflicts that must be resolved"** (`mergeStateStatus` is `DIRTY`). The same lines changed on `main` since the branch started. Bring the branch up to date, resolve each conflicted file, test, and push:

  ```powershell
  git fetch origin
  git switch <branch>
  git rebase origin/main
  ```

  For each file Git names: edit it to keep the right lines, then `git add <file>` and `git rebase --continue`. When the rebase ends, run the tests, then `git push --force-with-lease`.

### What you see is an old copy

**What you see.** A fix that was merged isn't there, a file or section the docs mention doesn't exist, or a page on GitHub still shows the old text.

**Cause.** The folder is on another branch, is behind `main`, or is a second clone or worktree; or the browser shows a cached page.

**Confirm.**

```powershell
git rev-parse --show-toplevel; git branch --show-current
git fetch origin; git status --short --branch
git worktree list
```

`git status` says `behind` when `main` has commits this folder hasn't got. `git worktree list` shows whether there are other folders for the same repository.

**Fix.** Switch to `main` and bring it up to date, then reload the page in the browser with Ctrl+F5:

```powershell
git switch main
git pull
```

## Entra ID and Azure sign-in

### "signed in to a tenant that isn't the one in tenant.local.json"

**What you see,** from `setup.ps1` or the deploy scripts:

```text
The Azure CLI is signed in to a tenant that isn't the one in tenant.local.json. These scripts refuse to change any other tenant. Nothing was changed.
```

**Cause.** The Azure CLI's current tenant differs from the file. Either you are signed in elsewhere, or the file holds another id. Both a tenant id and a subscription id are GUIDs, and `az account show` prints both, so a subscription id often ends up where the tenant id belongs.

**Confirm,** without printing either id. The first line says `True` when the file matches the CLI's tenant; the second says `True` when the file holds the subscription id instead:

```powershell
(Get-Content infra/entra/tenant.local.json -Raw | ConvertFrom-Json).tenantId -eq (az account show --query tenantId --output tsv)
(Get-Content infra/entra/tenant.local.json -Raw | ConvertFrom-Json).tenantId -eq (az account show --query id --output tsv)
```

**Fix.** If you sign in to more than one tenant, give this project its own sign-in first, in this terminal, with `. infra/tools/Use-AzureProfile.ps1`. It says whether that profile is signed in and whether its tenant matches the file, without printing either id, and prints the `az login` command if it isn't signed in. See [4.1](getting-started.md#41-sign-in-with-the-azure-cli-to-the-right-tenant).

If the file holds the wrong id, sign in to the right tenant, then write its id into the file from the CLI, which prints nothing. Only `tenantId` changes; a `subscriptionId` already in the file stays, because the deploy scripts need both:

```powershell
az login --tenant <your-tenant-id> --allow-no-subscriptions
$file = 'infra/entra/tenant.local.json'
$pin = if (Test-Path $file) { Get-Content $file -Raw | ConvertFrom-Json -AsHashtable } else { @{} }
$pin.tenantId = az account show --query tenantId --output tsv
$pin | ConvertTo-Json | Set-Content $file
```

For the deploy, the file also holds `subscriptionId`: the [runbook](azure-runbook.md#pin-the-subscription-the-first-time-only) writes it. `pwsh infra/doctor.ps1 -Entra` checks the tenant too, and its failure names `Use-AzureProfile.ps1`. In a new terminal, dot-source the script again before running the scripts.

### The wrong folder or the wrong branch

**What you see.**

```text
Create infra/entra/tenant.local.json from tenant.local.json.example, with the id of the only tenant these scripts may change. Nothing was changed.
```

Or `The argument 'infra/entra/setup.ps1' is not recognized as the name of a script file`, or a script that behaves as an older version did.

**Cause.** The terminal is in another folder, another clone or worktree, or on an old branch. `tenant.local.json` is ignored by Git, so it exists only in the folder where it was written: a second clone or worktree hasn't got it.

**Confirm.**

```powershell
git rev-parse --show-toplevel; git branch --show-current
Test-Path infra/entra/tenant.local.json
```

**Fix.** Go to the repository's root on `main`, and bring it up to date:

```powershell
Set-Location (git rev-parse --show-toplevel)
git switch main
git pull
```

In a second clone or worktree, write `tenant.local.json` again as in [4.2](getting-started.md#42-name-the-only-tenant-the-scripts-may-change). The AppHost's user-secrets are shared between clones, because they are kept under the AppHost's user-secrets id, not in the folder.

### A role given late isn't seen for up to 24 hours

**What you see.** In Azure: after the deploy, calls from the API to the MCP server, or from the MCP server to Data API builder, are refused, and `verify.ps1` fails "The MCP server reads Azure SQL through Data API builder". On your computer: the page says your account has no chat role, though it has one.

**Cause.** An app role travels inside the access token. A token fetched before the role was given doesn't have it, and stays in use until it expires. Azure caches a managed identity's token for up to 24 hours, and restarting the apps doesn't clear it. A user's token lasts until they sign in again.

**Confirm.** In Azure: `setup.ps1 -Azure` (runbook step 13) ran after something had already called the app. On your computer: the role is listed under `agenticai-api` in **Enterprise applications**, **Users and groups**, in the [Entra admin centre](https://entra.microsoft.com).

**Fix.** On your computer: sign out of the chat, wait a few minutes, and sign in again. In Azure, run step 13 straight after the deploy, before anything calls the app. If it ran too late, there is no command that clears Azure's cache: tear down and deploy again, as [the runbook](azure-runbook.md#3-entra-id-then-the-session) describes, or wait 24 hours. New managed identities start with no cached token.

### The header says "No chat role" for a user who has a role

**Cause.** Before [#29](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/pull/29), the header read the web app's own sign-in token, which never carries the API's roles. Since then, a new role takes a few minutes to reach a new sign-in.

**Confirm.** `git log --oneline -1` is newer than #29, and the role is listed under `agenticai-api` in **Enterprise applications**.

**Fix.** `git pull`. Then sign out, wait a few minutes and sign in again.

### The page says your account has no chat role

**Cause.** The user has neither role.

**Fix.** Assign one, as in [4.5](getting-started.md#45-give-the-roles-and-try-each).

### Microsoft's page says the redirect URI doesn't match (`AADSTS50011`)

**Cause.** The chat was opened at another address, such as `127.0.0.1` or another port.

**Fix.** Open exactly that address:

```powershell
Start-Process https://localhost:5301
```

### Sign-in fails about a month after the setup

**Cause.** The client secrets that `setup.ps1` created expire after 30 days.

**Fix.** Remove the app registrations and create them again:

```powershell
pwsh infra/entra/teardown.ps1
pwsh infra/entra/setup.ps1
```

### `setup.ps1` stops part way with "Insufficient privileges"

**Cause.** Your account can't create app registrations or assign app roles.

**Fix.** Sign in with an account that has one of the roles in [step 4](getting-started.md#4-entra-id-step-by-step), then run `pwsh infra/entra/teardown.ps1` and `pwsh infra/entra/setup.ps1`.

### `setup.ps1`: "The property 'Count' cannot be found on this object"

**Cause.** A fault in versions before [#25](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/pull/25), on a tenant with none of the app registrations. It stopped before creating anything.

**Fix.** `git pull`, then run the setup again.

## Tests and evaluations

### `dotnet test` fails at once with a handshake error, or hangs

**What you see.** "A new handshake ... was received for the test application that doesn't match the previous handshake", or the run never ends.

**Cause.** Not fully known. It is intermittent: the next runs passed. [Issue 12](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/12) tracks whether `--hangdump` triggers it.

**Confirm.** Look for test processes still running from an earlier run:

```powershell
Get-Process testhost*, *Tests -ErrorAction SilentlyContinue | Format-Table Id, ProcessName, StartTime
```

**Fix.** Run the tests again once no other test run is going. Stop each leftover test process by its id, never every `dotnet` process: `Stop-Process -Id <id>`.

### An evaluation stops part way with a network error, or a model download fails

**Cause.** The connection dropped while pulling a model or calling one.

**Fix.** Run it again. On GitHub, use **Re-run failed jobs** ([decision 23](adr/0023-evaluation-gate.md#rerunning-after-a-failure)).
