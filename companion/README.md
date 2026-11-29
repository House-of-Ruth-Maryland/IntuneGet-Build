# Windows snooze companion prototype

This is an isolated, default-inactive prototype. It is not wired into the server, its feature
switches, or the hosted packaging workflow. The existing timed-snooze scripts remain blocked
draft work: returning Retry during a long snooze exhausts Intune's retry budget.

The companion owns the question **before** Intune starts an install. An unelevated UI talks to a
SYSTEM service. Only the service can write the protected history. A read-only requirement gate
admits an exact signed campaign/deployment once the user releases it or the policy limits expire.
The intended handoff is Intune's real silent install and real detection; that handoff is not yet
verified by this prototype. There is no staged-success marker,
installer launched by a task, delayed installer process, or IME cache/service workaround.

The target may truthfully be **Not applicable** while its prerequisite is unmet. The service
retains the saved reminder; the current UI hides while snoozed and read-only status exposes the time.
Install now releases this test campaign for Intune reevaluation, with no exact-minute
installation promise. This reporting and actual requirement reevaluation are **pilot gates**, not
established facts from unit tests. A native installer failure remains a genuine failure.

## Build and logic tests

Requires the .NET 10 SDK. No third-party NuGet package is used.

```sh
dotnet run --project companion/Host -- --self-test
dotnet publish companion/Host -c Release -r win-arm64 --self-contained true -o companion/artifacts/win-arm64
dotnet publish companion/Ui -c Release -r win-arm64 --self-contained true -o companion/artifacts/win-arm64
```

The portable tests check time/count boundaries, final-choice persistence, idempotency, stale
requests, DST, corruption and history loss. They do not prove Windows ACLs, signatures, UI,
Intune reporting, reboot behavior or handoff latency. The PR workflow runs the portable checks
on Linux and Windows and builds ARM64. x64 rollout requires separate native acceptance.

## Windows components

- `Snooze.Host.exe --service`: SCM service, no interactive desktop. Signed machine-audience policy
  is verified before it can activate a campaign. Private state is durably replaced before an
  acknowledgement. A missing previously registered ledger fails closed rather than resetting.
- `Snooze.Host.exe --gate <campaign> <digest>`: SYSTEM-only, stdout exactly `0` or `1`, exit 0.
  It validates the pipe server's SCM process identity, executable path, trusted Authenticode
  publisher and protected trust pin. An unavailable/untrusted prerequisite returns `0`.
- `Snooze.Host.exe --status <campaign>`: read-only status in the caller's interactive session.
- `Snooze.Ui.exe --campaign <campaign>`: native Windows dialog in the user's session. It supplies
  only bounded actions, an expected revision, one-use challenge and idempotency identity. The
  service authenticates the caller's actual logon SID/session; there is no command or date IPC.
- `scripts/Eligibility.ps1`: template for an Intune system/64-bit Integer Equals 1 requirement.
  Packaging must replace the synthetic IDs/hash, sign it and verify its readback before assigning
  a fresh harmless target. Actual target detection takes precedence over companion absence.

Only the service writes state/policy. Pipe DACLs grant specific rights to the correct logon SID;
the gate endpoint is SYSTEM-only and network callers are denied. Peer verification prevents a
user-created pipe from manufacturing eligibility. Standard-user tampering and pipe squatting
remain required native acceptance checks. Administrators/compromised SYSTEM are outside that
boundary. Policy revision/deployment changes deliberately fail closed; automatic migration is
not implemented in this prototype.

## Pilot installation and signing

`scripts/Install-Pilot.ps1` is **only** for an explicitly approved isolated Windows VM, run as
SYSTEM. It creates a dedicated nonexportable, 14-day **test** code-signing certificate and trusts
its public certificate in that VM's LocalMachine Root/TrustedPublisher stores. It signs the
prototype binaries and a seven-day machine-bound manifest. This is test signing, not an enterprise
publisher or production trust deployment. No private key/certificate/binary/evidence belongs in
this public repository. Runtime artifacts are gitignored.

The script installs only the isolated companion service and its protected directories. It does
not enable user logon startup, show a dialog, call Graph or change an Intune assignment. Coordinate
the first actual UI launch. Do not use this test certificate on staff devices.

`New-PilotCampaign.ps1` creates a separate signed test campaign as SYSTEM; it refuses to overwrite
history. Keep boundary/security scenarios separate from a real user's saved choice. The harmless
target writes only its own isolated version marker; that marker is the target's actual test
installation, never a placeholder for staging another app.

## Required acceptance and cleanup

Before claiming readiness, prove:

1. The intended pilot group has exactly the one approved VM, including its device identity.
2. A fresh harmless target remains unexecuted and neither falsely Failed nor Installed across
   the old retry window, a coordinated reboot and offline waiting. Inspect cloud and IME evidence.
3. Real Remind me in an hour / Tomorrow at 9 a.m. choices, no repeat prompt/count during the saved wait, and correct local
   nine, final-choice, day/date, timeout and concurrent-request behavior.
4. Ready causes real Intune requirement reevaluation and a silent install. Measure each stage;
   a sync acknowledgement is not install proof. No direct companion install is an acceptable substitute.
5. Missing service, untrusted policy, peer spoofing, standard-user writes, ledger corruption,
   service restart and interrupted acknowledgements cannot reset the budget or release early.
6. Genuine detection/installer failures remain truthful; installed target detection remains true
   without the companion. Cleanup leaves no unintended rule, task, service or certificate.

Use a reversible firewall-only offline test with independently verified timed cleanup. Do not
disable the VM's network adapter. Coordinate user clicks and any restart first. Keep the legacy
pilot assignment and its evidence separate.

Remove **new** prototype assignments and confirm no install is in flight before running
`Uninstall-Pilot.ps1 -AssignmentsRemoved`. It removes the isolated service/binaries and dedicated
test trust; state/evidence stays unless `-RemoveEvidence` is explicitly supplied. Do not remove
the gate from an assigned target, and do not assume assignment removal reaches an offline PC
immediately. The legacy pilot is never changed by this cleanup.

There is no production activation, general rollout, campaign migration, server telemetry,
automatic sync broker, or service recovery/update guarantee in this prototype. These require
review and additional acceptance before enabling a new capability version.

## Current validation status

The portable logic suite and the native ARM64 logic suite each passed 27 checks. The complete
patched application check passed 6,733 tests, including Help and compiler checks. On the isolated
VM, the signed service starts, an unreleased campaign returns `0`, and stopping/restarting the
service preserves its activation time, choice count, reminder and eligibility. The gate returns
`0` while the service is stopped. These checks do not establish the remaining acceptance gates.

No companion dialog has been launched and no new harmless-target Intune app has been created or
assigned. Real choices, reboot/offline persistence, cloud waiting status and actual Intune
reevaluation/install latency remain pending. Earlier legacy-script pilot evidence must not be
treated as companion acceptance.

The restricted-token test harness currently fails before the child initializes, with Windows
status `0xC0000142`, using both PowerShell and the native host. An interactive administrator token
is not a substitute for a standard-user test. Standard-user ACL/IPC and pipe-squatting acceptance
therefore remain blocked; the harness must not be reported as passing or used to weaken desktop,
UAC, service or filesystem permissions. The temporary probe task was removed. The isolated
service, dedicated VM-only test trust and evidence are intentionally retained for the next
coordinated pilot step; this is not completed decommissioning.
