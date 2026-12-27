# IntuneGet-Build: working rules

Builds HRM's IntuneGet image (upstream `ugurkocde/IntuneGet` plus the patches in `patches/`) and
tells HRM's IntuneGet VM which image to run. The server stores its data in SQLite
(`DATABASE_MODE=sqlite`); a move to Supabase is possible later, so keep deploy steps
database-agnostic.

**This repo is public.** No secrets, hostnames, IP addresses, resource names or client data in
any file, commit, issue or PR. Server details live in the private IntuneGet-Workflows repo and
HRM IT notes.

## Files

| Path | What it is |
|---|---|
| `upstream-ref` | Upstream release tag the build uses (for example `v0.8.2`) and, on the second line, the commit it pointed at when it was checked. The build fails if the tag has moved since. |
| `patches/*.patch` | HRM changes, one patch per feature, applied in name order with `git apply`. No two patches change the same file. What each covers and why: README. |
| `deploy/version` | Image tag the server should run (for example `v0.8.2-hrm.1`) and, on the second line, the image digest the build recorded. The VM refuses the tag if it no longer points at that digest. **Changing it on `main` deploys to production.** |
| `deploy/intuneget-deploy.sh` | The VM's deploy script. |
| `deploy/systemd/` | VM timers: deploy check every 5 minutes, update check and notifications twice a day, scheduled update start hourly (patch 0030), optional startup Beta report collection hourly (patch 0044), Intune self-test daily at 7:15 AM New York (patch 0032). |
| `deploy/cloudflared-apt-update.sh` | Nightly tunnel client update on the VM. |
| `deploy/intuneget-status.sh` | Writes the status file the Home page's Server status card and the IT dashboard report read (patches 0056 and 0057 add checks). |
| `deploy/intuneget-watchdog.py` | Every 5 minutes: checks the app's health and the status file and posts to IT Ops in Teams when a problem is confirmed and when it clears. |
| `deploy/intuneget-curated-refresh.sh` | Daily: downloads upstream's latest signed curated catalog for patch 0011. |
| `deploy/intuneget-backup.py` | Nightly database backup. Restore steps are in HRM's private IT notes. |
| `deploy/tests/` | Python tests for the status script's `checks.versionSync` field and the watchdog's alerts (stub commands, temporary files). `scripts/check-app.sh full` runs them. |
| `.github/workflows/upstream-check.yml` | Weekly: newer upstream release? Test the patches on it and open the "Build upstream" PR (or an issue). |
| `.github/workflows/build.yml` | On `main` changes to `upstream-ref`, patches or branding: confirm the merged PR's "Patched app checks passed" succeeded (security review S8; a run started by hand skips this), check Help (below), build `<tag>-hrm.<n>` and open the "Deploy" PR. |
| `.github/workflows/tests.yml` | For code PR revisions: apply pinned patches, cache npm downloads, check Help and both app/packager types, audit production dependencies of app and packager (`npm audit --omit=dev`, moderate and above), then run the full regression suite once. Deploy-only PRs and description edits do not run the suite. Manual dispatch covers bot-created upgrade PRs. |
| `scripts/check-app.sh` | Shared local/PR validation entry point for a patched tree with dependencies installed. `related` runs affected tests during iteration; `full` checks Help, both compiler configurations and all tests. |
| `.github/workflows/help-check.yml` | On PRs that change patches, `upstream-ref` or `deploy/` (not `deploy/version`): run the Help check and require "Help and tooltips checked" ticked in the PR description. |
| `docs/mcp-api.md` | The MCP read API contract (patch 0055): endpoints, parameters, response fields with fake examples, and where the server differs from the MCP Worker's first contract. |
| `scripts/check-help.mjs` | The Help check: every on-screen label a Help section lists in `uiLabels` (patch 0034) still exists in the app, every time Help gives matches a timer in `deploy/systemd/`, and HRM's tooltips and hints keep the writing rules. Run by the build, the weekly upstream check and PRs. |
| `scripts/check-public-safe.mjs` | This repo is public. Fails the PR checks when a tracked file holds a key or token, a registry address, a staff email, an internal host name, an ID that is not an obvious placeholder, or server and access design notes. Prints file, line and kind, never the value. Those notes belong in HRM's private IT notes. |
| `scripts/migration-numbers.mjs` | Finds SQLite migration numbers the way `lib/db/sqlite-migrations.ts` defines them (`version: N,` on its own line or inline), in upstream's file and in the lines the patches add to that file only. The weekly upstream check uses it to flag HRM migrations that upstream has reached; `scripts/check-app.sh full` runs its tests. |

## Registry and sign-in

The registry address and the sign-in IDs the build uses are repo secrets (`ACR_LOGIN_SERVER`, `AZURE_CLIENT_ID`,
`AZURE_TENANT_ID`). Never move them to variables, and keep registry and resource names out of files,
logs and step output. Pass tokens to `curl` and `docker` on stdin, never as command arguments.
The rest is in HRM's private IT notes.

## Release flow

1. Weekly check opens **"Build upstream vX"**. Read the release notes and the checks table.
2. If the PR says the packaging workflow changed: update `.github/workflows/package-intunewin.yml`
   in IntuneGet-Workflows to the vX version (from upstream's `.github/workflows-reference/`) in its
   own PR. Merge it right before the Deploy PR, not earlier, because the running server still
   expects the old one.
3. Run Patched app checks on the bot's PR by hand (Actions, Patched app checks, Run workflow on its
   branch); GitHub doesn't start them for a PR the Actions token opened, and the build refuses a
   merge whose PR has no passed "Patched app checks passed". Then merge "Build upstream vX". The
   image builds and **"Deploy vX-hrm.N"** opens.
4. Merging the Deploy PR deploys to production. Only David approves this.
5. Within about 5 minutes the VM backs up, upgrades and checks health. Confirm on the VM:
   `sudo intuneget-deploy status` and `journalctl -u intuneget-deploy -n 50`.

## Changing or reworking a patch

- Patches are grouped by feature (README, "Patches"), and **every changed file belongs to exactly one
  patch**, so the patches don't overlap and apply in any order. A change to a file goes in the patch
  that already holds it (`grep -l '^diff --git a/<path> ' patches/*.patch`); a new file goes in the
  patch for its feature. Never let two patches touch the same file.
- Old patch numbers (0001 to 0060) in this file, in code comments ("HRM patch NNNN") and in
  CHANGELOG.md are history. README's "Patch history" table says which current patch holds each one.
- The working copy of the edits is a clone of upstream in `~/Developer/third-party/intuneget-deploy`,
  at the commit in `upstream-ref` with all patches applied. Make the change there, then regenerate
  each patch you touched from the upstream commit with only that patch's files:
  `git diff <upstream commit> -- $(grep '^diff --git' patches/00NN-<feature>.patch | awk '{print substr($4,3)}') <new files> > patches/00NN-<feature>.patch`.
  New files must be staged (`git add -N`) to appear in the diff.
- Check every patch applies, in order, to a clean checkout of the tag in `upstream-ref`, the same way
  the build does (`git apply`).
- Install dependencies once per lockfile change: `npm ci --no-audit --no-fund` and
  `(cd packager && npm ci --ignore-scripts --no-audit --no-fund)` in the patched tree.
- During implementation, use focused tests or `scripts/check-app.sh <patched tree> related <source files>`.
  Run `scripts/check-app.sh <patched tree> full` once after the final changes, and again only after
  new relevant changes, a failure or an unresolved concern. Full mode checks Help, app types,
  packager types with its own compiler, and all tests. Compare failures with upstream when needed.
- Keep the default process workers and per-file test isolation enabled. A thread-pool benchmark
  was faster but failed follow-up native-code validation; do not disable isolation or drop database,
  authorization, timeout or installer regressions for speed.
- Code PRs run the full suite in Patched app regression checks. Description edits do not rerun it;
  Deploy PRs reuse the tested code and built image. The build still checks Help against its exact
  app/timer inputs and compiles the production image. VM health and Windows installer QA are
  different checks and stay in place. Bot-created upgrade PRs may need a manual workflow dispatch
  because GitHub does not trigger another workflow from a PR opened with the Actions token.
- When a patch calls something new from a module that upstream tests mock with `vi.mock`, add it to
  that mock in the same patch.
- **Migration numbers:** every HRM SQLite migration is in `lib/db/sqlite-migrations.ts`, which is in
  `0003-database.patch` (HRM uses 9 to 31 today, with upstream v0.8.6 callback ownership at 28). A new migration takes
  the next number after the highest of both. Use `IF NOT EXISTS` so a table created by an earlier build is kept. If upstream reaches the
  same number, renumber the HRM migration above upstream's highest before building. The weekly check flags this.
- **App mapping IDs:** `0002-self-hosted-fixes.patch` (was patch 0004) checks that every built-in app mapping resolves in WinGet. Run it on a
  patched tree with `VALIDATE_WINGET_IDS=1 GITHUB_TOKEN=$(gh auth token) npx vitest run lib/__tests__/app-mappings-winget.test.ts`.
  Fix a failing ID only after confirming the replacement's package name matches the product; add products
  that WinGet doesn't distribute to `NOT_IN_WINGET` in that test.
- A patch change on `main` builds a new `hrm.N` and opens a Deploy PR.
- Update the patch table in README.md and add a CHANGELOG.md entry.

## Notifications

Messages to Teams and other webhooks carry app names, versions, links and error text only; never add device,
user or client details to them. Setup and sign-in for the channel are in HRM's private IT notes.

## Access to the app

Who can use the app, and how the server checks it, are described in HRM's private IT notes.

## IT dashboard status report

The report holds counts and states only: never add app names, staff names or emails, tenant IDs, device
names or error text to it. Setup is in HRM's private IT notes.

## MCP read API

Patch 0011 also owns four optional POST actions. Keep the GET paths read only. Never enable actions
by default. Use the private Worker repo's `docs/mcp-actions.md` for staging and rollback. Configure
`MCP_PERSON_ACCESS_AUD` for the Worker app and confirm the tenant and admin group before setting
`HRM_MCP_ACTIONS` to `on`. Require staging and David's approval for production. Preserve the
one-process model for previews, check coordination and install throttling. Never cache membership.

The read-only API's contract is `docs/mcp-api.md`; change it in the same PR as the patch and tell whoever keeps
the Worker. Answers hold names, IDs, versions, counts, group names and codes only: never staff emails, user or tenant IDs,
device names, descriptions, installer URLs or raw error text. GET only; it never writes. Setup is in HRM's private IT notes.

## Old copies

Patch 0042 (with 0050's timing) removes older Intune copies of an app that IntuneGet deployed, at the
3:30 update check. Each old copy is removed once all of these hold:

- the next version replaced it 7 or more days ago (counted per old copy, so apps released more often
  than weekly still get cleaned),
- the newest copy has healthy installs (at least 1 successful install, failures 10% or less),
- the newest copy supersedes it (directly or through other copies of the app),
- the newest copy already has every one of its groups, with the same intent and filter,
- no pilot, retirement, going back or deployment of the app is under way.

The copy you would roll back to (the one the newest replaced) is always kept for its first 7 days.
It deletes from Intune, so keep these rules strict: never widen it to copies added by hand, removal
copies, or copies whose groups differ. To turn it off, set `HRM_OLD_COPY_CLEANUP=off` in the server's settings (see HRM's private IT notes).

## Deploys and rollback

Roll back by reverting the Deploy PR. A failed deploy rolls back by itself; after fixing the cause the VM can be told to
try again. The procedures are in HRM's private IT notes.

## Off-site database backups

The database is backed up nightly. Details and restore steps are in HRM's private IT notes.

## VM setup

Updates to the deploy script or `deploy/systemd/` don't reach the server by themselves. The install steps are in
HRM's private IT notes. Install the deploy script before merging the first Deploy PR whose `deploy/version` has a digest line.

## How we work

- Ask before every push to `main`, and say what it triggers: patch, `upstream-ref` or branding changes
  start a build; `deploy/version` changes deploy to production.
- Never merge a Deploy PR or change `deploy/version` without David saying so in that conversation.
- Third-party services stay in test mode; secrets only in GitHub secrets or root-only files on the VM.
- Update CHANGELOG.md for every change to what the server runs or how it deploys.
- **Help and tooltips stay true to every build.** Run the `help-writer` agent
  (`.claude/agents/help-writer.md`) before committing any change to a patch, a deploy script or a VM
  timer, and on every "Build upstream" PR (against upstream's changes). When the app's logic changes,
  it rewrites the task guides, their visual focus labels, grouped reference rules, and the
  tooltips and hints that describe it. Keep primary workflows short; preserve existing guide IDs
  and related links. Details belong in named collapsed groups, not new unstructured paragraphs. Fold its edits into the patch that changes the behaviour (or a Help-only patch), run
  `node scripts/check-help.mjs <patched tree> .`, and tick `- [x] Help and tooltips checked: <what
  changed>` in the PR description. The PR check and the build fail without them.
- **Help is always updated by the `help-writer` agent, never by hand.** Don't edit
  `lib/hrm/help-content.ts`, `lib/hrm/help-guides.ts`, Help illustrations, tooltips or hints directly;
  give the change to `help-writer` and fold in what it writes. This applies to every session,
  subagent and Orca worker: any task spec that changes a patch, a deploy script or a timer must tell
  the worker to run `help-writer` and report what Help text it changed.

## Retire

When upstream fixes what the patches cover, run upstream's image (`ghcr.io/ugurkocde/intuneget:<tag>`):
point the VM at it (steps in HRM's private IT notes), then archive this repo.
