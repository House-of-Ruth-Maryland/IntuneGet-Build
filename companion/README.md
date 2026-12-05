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
  It validates the pipe server's running own-process SCM identity, protected LocalSystem
  executable/command configuration, trusted Authenticode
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

The script installs only the isolated companion service and its protected directories. Logon
startup is opt-in with `-EnableLogonStartup`; without it the installer registers no UI startup.
It never shows a dialog in an existing session, calls Graph or changes an Intune assignment.
Coordinate the first actual UI launch or new sign-in. Do not use this test certificate on staff devices.

`New-PilotCampaign.ps1` creates a separate signed test campaign as SYSTEM; it refuses to overwrite
history. Keep boundary/security scenarios separate from a real user's saved choice. The harmless
target writes only its own isolated version marker; that marker is the target's actual test
installation, never a placeholder for staging another app.

### Opt-in user sign-in startup

On the approved VM, SYSTEM can enroll one existing campaign without reinstalling or resetting it:

```powershell
.\Set-PilotLogonStartup.ps1 -CampaignId <existing-campaign-guid>
.\Test-PilotLogonStartup.ps1 -CampaignId <existing-campaign-guid>
# Stop future sign-in launches for this campaign; preserve all saved choices:
.\Set-PilotLogonStartup.ps1 -CampaignId <existing-campaign-guid> -Disable
```

Enrollment verifies the installed UI's pinned Authenticode publisher and the protected campaign's
signature, machine audience and validity before writing a 64-bit HKLM `Run` value. Its command is
the fixed quoted installed UI path and that campaign GUID; no caller-provided command is accepted.
At a new interactive sign-in, Windows launches the existing `asInvoker` UI as the signed-in user,
including a local standard user. This does not launch a SYSTEM dialog or grant access to state.
The service's authenticated session pipe and protected ledger remain the authorities. A saved wait
stays quiet without another deferral; Ready exits; an available choice uses the existing dialog.
The per-session/campaign mutex suppresses duplicate shortcut/startup launches. No installer runs.

Each explicitly enrolled campaign starts for users signing into this single pilot VM. Do not
enroll every test campaign indiscriminately. Enrollment is idempotent and does not launch anything
in a current session. Windows can delay `Run` processing, and user/startup policy can disable it;
this prototype provides no guaranteed launch time or background reminder while signed out. See
[Microsoft's Run key documentation](https://learn.microsoft.com/en-us/windows/win32/setupapi/run-and-runonce-registry-keys).
The UI retries quietly if its trusted service is temporarily unavailable. A campaign that becomes
Ready exits on each subsequent sign-in; remove its enrollment when retiring it. Uninstall removes
only this prototype's named campaign startup values, in addition to its existing cleanup.
Native logon launch, standard-user ownership and quiet waiting still require a coordinated sign-in
acceptance check; successful registry readback alone does not prove Windows launched the UI.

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

The harmless target is assigned Required only to the verified one-device pilot group. Saved
portal assignment readback matches; actual signed Intune requirement execution returns `0`,
and cloud device status is Not applicable because the script requirement is not met. Endpoint
observations extend 21 minutes beyond initial requirement execution with no installation,
consumed choice or reporting error. The 26-checkpoint journal began five minutes after evaluation
and contains a four-minute RPC gap; this is not continuous telemetry. Firewall-only prerequisite
checks preserve the gate and budget, including a separate Ready positive control and verified
independent timed cleanup. Actual offline Intune reevaluation is still unproven.

The first coordinated UI attempt did not establish a visible dialog and incorrectly recorded
a dismissal without consuming a choice. Both native dialog structures now use the Win32
one-byte packing, checked by a layout-only self-test. Failed native HRESULTs throw before a
choice request, so a rendering failure cannot become a saved dismissal. Local and native ARM64
layout checks pass. Subsequent coordinated ARM64 tests established real hour and Eastern Tomorrow
choices, one consumed deferral per choice and quiet immediate reopening. The final-choice test
retained its full promised hour, then the real gate returned `1` about ten seconds after expiry,
with its original timestamp and count unchanged. A fresh separate local standard-user choice also
passed, followed by a normal Windows restart: the automatic service resumed, all compared choice
fields matched the pre-boot snapshot, the gate stayed `0` during the wait, and David confirmed
shortcut reopening stayed quiet. These unassigned click fixtures do not establish a real target install.
An earlier separate target installed through Intune after its three-day limit; user-release handoff,
offline/reconnect reporting and remaining failure/detection acceptance still need evidence. Earlier
legacy-script pilot evidence must not be treated as companion acceptance.

The reduced-user native probe now passes own-session status, SYSTEM-only gate denial, protected
directory write denial, invalid-action rejection and unchanged count/reminder/eligibility.
The token has administrators disabled and only the traverse-check privilege enabled; this is a
synthetic reduced token of the existing signed-in user, not a separate standard-user account.
A reduced-user fake gate successfully bound and connected while the isolated service was stopped,
but could not manufacture eligibility: the real Ready campaign returned `1` before/after service
restoration and the fake reply returned `0`. `Test-PipeSpoofServer.ps1` is only the bounded test
actor, not a service or startup component.

Diagnostics found and corrected three issues: inherited token defaults caused `0xC0000142`;
`WindowsIdentity.Groups` omits logon IDs, so session discovery now uses `TokenLogonSid`; and reduced
users cannot necessarily open a SYSTEM process. Peer verification now uses the SCM's read-only
running PID/type and protected exact LocalSystem command, together with the pinned signature.
The harness changes only its disposable token's defaults for newly created objects (SYSTEM and
the actual user); it does not change existing desktop, UAC, service, process or filesystem ACLs.
See Microsoft's [token information classes](https://learn.microsoft.com/en-us/windows/win32/api/winnt/ne-winnt-token_information_class),
[.NET group filtering](https://github.com/dotnet/runtime/blob/main/src/libraries/System.Security.Principal.Windows/src/System/Security/Principal/WindowsIdentity.cs),
and [service configuration query](https://learn.microsoft.com/en-us/windows/win32/api/winsvc/nf-winsvc-queryserviceconfigw).
These targeted passes do not establish every native gate or x64 acceptance. The later separate
standard-user sign-in and coordinated choice/reboot checks are described above.

Sign-in registration passed five native checks: repeated enrollment, disable/re-enroll, rejecting
an unknown campaign, exact 64-bit Run command with unrelated entries retained, and unchanged
durable choice/eligibility fields. Only the fresh local D campaign is enrolled on the approved VM.
Actual automatic launch on a new sign-in remains pending coordination; no extra sign-out or reboot
was initiated for that test. Portable logic remains 27/27 and the UI Release build passes.

The temporary probe task and diagnostic executable were removed. The isolated service, dedicated
VM-only test trust and evidence are intentionally retained for the next coordinated pilot step;
this is not completed decommissioning.
