# Validation evidence

These observations were made on Windows on 9–16 December 2026. A passing probe
does not mean the complete launcher is finished. See the current
[progress and remaining work](progress.md) checklist. Earlier sections retain
their historical counts and limits; they are not current completion claims.

## Tray Quit on the current Desktop build

The isolated profile remained running after the user tried Dock's tray Quit
on Desktop 26.1215.5372.0. Dock's previous shortcut fallback tried to show
the hidden window directly and ran a synchronous keyboard call on its UI
thread. The installed build has the Ctrl+Q Quit accelerator and exposes no
native Win32 menu on the account window.

Dock now runs Quit in the background. It uses Codex's normal restore path
for an existing hidden window and checks the account's PID, creation time,
visibility and foreground window before it queues the shortcut. It waits up
to ten seconds for the selected process to exit after sending Quit and reports
an error if the process stays alive. A hidden-window regression test checks
that the shortcut helper leaves a hidden fixture hidden.

The new companion was deployed while both Codex processes kept their
identities. Evidence is under `artifacts/tray-quit/deploy-6c04f76c`.
The full suite passed 1,061 checks and the native process-group probe.

The window that was frozen before deployment still did not quit. With the
user's approval, that specific isolated profile process tree was force-closed.
Dock reopened its saved profile in a new process with a visible main window.
The default account kept its PID and creation time. The user then closed the
fresh window with X and confirmed tray Quit showed Stopped. Process discovery
confirmed that the isolated account exited and the default account retained
its original PID and creation time.

## Isolated profile restore after a Windows update

The isolated profile was still running on Desktop 26.1209.5187.0 after
Windows installed Desktop 26.1215.5372.0 and primary runtime 26.1218.836.0.
Dock's row and tray both tried the older executable for native restore.
Windows SideBySide event 33 identified a missing 159.0.8154.59 assembly.
The old manifest was absent and the new package's manifest was present.

The launcher now pins the current package pair and bundled assets for
isolated launches. Each recognized Desktop version has its own restore hashes.
Windows error 14001 reports that the old account is still running and gives
the quit/reopen recovery step. Dock did not replace the live account during
deployment. Both account PIDs and creation times matched before and after the
companion restart. Evidence is in `artifacts/isolated-runtime/deploy-3709c4ca`.

The full suite passed 1,060 checks and the native process-group probe. The
focused checks passed for compatibility (27), restore (29), and launcher
startup without hooks (9).

Quit left a white window and the old isolated process and backend were still
alive. With explicit user approval, the verified isolated process tree was
force-closed. Dock's normal shortcut then returned exit code 0. The isolated profile started on Desktop 26.1215.5372.0 with the saved isolated profile
directory and a visible main window. The default account kept its PID and
creation time. Manual verification of signed-in chats and restore after X is
tracked in [progress](progress.md).

## Launcher-only scope — 16 December 2026

The default account later showed Stopped and Dock rejected a fresh launch
against the older isolated-profile runtime pins. The user successfully started
it from Windows Search. Windows lists the official app as
`OpenAI.Codex_2p2nqsd0c76g0!App`. Dock now uses that Windows registration for
the default account without passing arguments or custom profile directories.
Capacity and existing-instance checks run before activation. A request to
restore the default account checks for the original process and a visible
window after activation. Isolated launches still use the existing pin checks.

The 29 focused restore checks passed. Windows initialized the registered
activation manager successfully. Deploying the companion from this build
preserved both running account process identities. Evidence is under
`artifacts/default-activation/deploy-83796ee6`. The user then confirmed Dock
opened the first profile. The default profile had a new process and the
isolated account retained its previous process identity.

The user explicitly deferred checkout coordination and authorized removal of
Dock's hooks. All 20 exact registered definitions were removed from the two
profiles, both plans marked uninstalled and the managed-mode marker removed.
No unrelated hooks were present; no global hook enablement/trust setting was
changed. Before/after hashes of `profiles.json`, `ownership.json`,
`native-sessions.json` and `machine-lifetimes.json` were unchanged.

Normal startup and shortcuts now use `LauncherApplication` rather than
`CheckoutProtection`. They start no checkout broker and do not read/reset its
metadata. The normal window/tray has no checkout controls or guard warnings.
The cleanup-only executable rejects prepare/install/verify operations before
accessing real profiles; hook/setup/enrollment tools are excluded from normal
builds/packages and retained only for tests or explicit legacy development.
Historical guides below are deferred evidence, not current activation steps.

The source passed **1,047 checks and the native process-group probe**. Nine new
checks cover both account rows, missing checkout controls/tray action, normal
guidance, no broker descriptor, tolerance/preservation of invalid legacy
metadata and cleanup's rejection of hook installation actions. This aggregate
includes deferred experiments; it does not qualify every active live workflow.
Latest build/log: `artifacts/launcher-only/full-test.log`. Process-event
subscription was unavailable in the test environment; discovery fallback ran.
The companion was deployed from that build. Both account main processes and
persistent cores retained their original PID/creation identities. Only the
stopped diagnostic broker's matching descriptor was removed; it has not been
recreated by normal startup. Legacy install/hook/enrollment files in the program
directory were archived with the previous companion; immutable components and
old ownership/recovery data remain intact. Deployment/backup evidence is under
`artifacts/launcher-only/deploy-20261216-152221-290441a0`.

The user manually confirmed the Checkouts button/menu and protection warning
are gone, and both accounts open and respond to “hi”. This is current
launcher-only smoke acceptance. Runtime cold-launch qualification, lifecycle,
routing, visual/performance and full release checks remain in [progress](progress.md).

A clean-source launcher-only ZIP built from `8b81781` passed entry/hash
verification. Its manifest reports managed setup unavailable, legacy cleanup
available and checkout protection disabled. `DockCleanup.exe` is included;
`DockHook.exe`, `DockSetup.exe` and `DockEnroll.exe` are excluded. The normal
build likewise produces only the launcher and cleanup executable (plus the
launcher config); test builds explicitly include legacy fixture tools.
Receipt: `artifacts/launcher-only/package-result.json`. This verifies the
preview payload, not the remaining install/update/removal acceptance.

## Earlier unavailable-connection checkpoint — 16 December 2026

The unavailable-connection repair passed **1,038 checks and the native
process-group probe**. This includes 30 diagnostic broker checks, 22
existing-account restore checks, 21 runtime
compatibility checks and the earlier 38 provider-state/namespace checks:
stable profile state
and SIDs, ledger-atomic state/project exclusion, interrupted preparation,
native directory identity and permissions, pinned-directory rename refusal,
schema loss/downgrade refusal and a concurrent allocation/admission race.
Latest logs/builds are under `artifacts/unavailable-broker`, including
`full-test.log`; restore evidence remains under `artifacts/runtime-restore`
and earlier state checks under `artifacts/provider-state`.
Process-event subscription returned Access denied in this test
environment; the existing periodic discovery fallback ran. That unavailable
subscription path was not qualified by the passing suite.

The registered provider-state store is not selected by normal provider launches.
The repaired companion was deployed; no registered provider-state preparation
was invoked, no trusted helper was replaced and no profile data was copied.
The earlier package baseline passed the read-only compatibility check before
the subsequent Desktop/runtime update described below.
Complete managed admission, running-account handoff and the remaining
two-account/release acceptance are unfinished.

### Restore after the 16 December package update

Windows registered Desktop `26.1212.4238.0` and primary runtime
`26.1215.218.0`, while the personal account remained open on the previously
validated `26.1209.5187.0` build. The launcher queried the new global package
before considering the existing process and incorrectly refused that restore.
The new bundle hash is
`3037e1c0b361f13e5150af8fc0d64c103a85c821971f241eaa36a46a83ef8023`;
the new bundled core hash is
`99abe8e68b162c0fea1b4ebd536bd71d15bfb573f5fd884bc1782c8b2cbc1a44`.
These observations do not qualify the new runtime for cold launches.

Restore now selects an exact existing account before global package discovery.
Visible windows use a PID/creation-bound focus action. Hidden accounts require
the known package/bundle and core for native per-profile activation, preserving
Electron's internal window state. Windows removed the old bundled core; a
previously supported cached copy matched its pinned hash and was used by the
activation hop. Unknown cache bytes cannot substitute for qualification.
Activation settings preserve the target frontend/backend paths and do not
inherit a newer account's CLI/relay overrides. Failed restore never falls back
to a cold launch. Ambiguous identities, a missing window and the two-account
cap remain guarded.

A package mismatch can also prevent managed-guard construction. The companion
now keeps its window controls available in that blocked managed state: it
preserves the installed marker/ownership and exposes unavailable readiness,
without starting a preview admission broker or granting handoff. Shortcuts
restore an existing window before trying to initialize a new managed source.

The source restore command exited 0 for the actual second account. After
deploying only the companion executable/config and restarting that exact
companion process, clicking the actual second row reported “Opened The isolated profile.” Its native window was visible/enabled and the user confirmed it
works. Both account main processes and persistent cores kept their PID and
creation identities. Trusted definitions and frozen helper bytes were untouched.
Deployment/backup evidence is under
`artifacts/runtime-restore/deploy-20261216-145349-12b75d36`.

## Evidence by feature

### Unavailable hook connection after the restore repair

The user subsequently reported “Hook blocked this message” with “The operation
has timed out”, and confirmed that disabling hooks allowed messaging. The
restore repair had left the managed guard unavailable and started no broker,
while old installed hooks still tried its stale descriptor. Restoring a window
had not restored managed prompt admission. Hook settings/trust are left at the
user's chosen state; none were enabled, disabled, removed or re-trusted by Dock.

Unavailable startup now publishes a diagnostic-only broker endpoint. It
reports the original readiness failure, denies prompt/tool/approval admission
using the normal hook schema, and ignores completion events without modifying
their barriers. It rejects all handoff, revocation and harness-admission
operations and runs no abandoned-payload revocation, completion monitor or
turn reconciliation. No preview admission policy is substituted. A persistent
launcher subtitle distinguishes available window controls from unavailable
checkout protection.

The client also requires the descriptor's PID/creation identity to be alive;
creation time alone can remain queryable for a retained, exited process object
and must not lead to a missing-pipe timeout. Thirty focused native IPC checks
cover the diagnostic status, event-specific replies, all completion events,
management/model refusal, preservation of pending enrollment/ledger/config,
the actual hook executable's wire response, server disposal and a retained
exited-PID endpoint. These tests run against disposable profiles. They do not
enable real hooks or qualify the updated runtime for managed work.

For the current launcher preview, leave Dock hooks disabled and use separate
worktrees/folders. Re-enabling them on an unavailable runtime still blocks
messages; the diagnostic channel is not a functional bypass for that gate.

The 1,038-check companion was deployed with frozen helpers and hook settings
untouched. Both account roots and persistent cores retained their original
creation identities. The installed read-only status call returned two explicit
unavailable profiles, `nativeTracking: false`, and the runtime failure reason;
its descriptor points to the new live companion PID. The Dock UI displayed
the persistent unavailable-protection subtitle and enabled-hook warning.
Deployment/backup evidence is under
`artifacts/unavailable-broker/deploy-20261216-150625-df06ecd8`; the live status
receipt is `artifacts/unavailable-broker/live-status.json`. Further UI testing
is manual at the user's request. The user confirmed both profiles respond to
“hi” with Dock hooks disabled. This verifies the current launcher-only messaging
smoke test, not managed admission, concurrent repository work or handoff.

| Check | Result | Evidence |
| --- | --- | --- |
| Distinct accounts at the same time | Passed for two accounts | The user signed into the personal test window; its locally cached core account ID differs from the original profile. Only equality was reported; tokens were not logged. |
| Separate frontend and backend directories | Observed | A test process used its own Chromium user-data directory and CODEX_HOME; its backend created its own databases, configuration, and sessions. |
| Background task after closing X | Passed | A task launched inside the personal Desktop window appended nine timestamps to a test file. After WM_CLOSE, the window was hidden while the sample count grew from six to nine and the completion file appeared. |
| Agent finishes after window closes | Passed | The test rollout contains tool completion, an assistant response, and task_complete at 15:04:06 UTC, after the window was hidden. |
| Restore without duplicate instance | Passed | Relaunching with the same profile settings reported “Opening in existing browser session.” The original test process survived and displayed the completed conversation. |
| Explicit per-profile Quit | Passed | Ctrl+Q exited the first unused test instance. Quitting the personal test instance also succeeded while the original account's app process remained alive. |
| Taskbar grouping identity | Passed at the window-property level | SHGetPropertyStoreForWindow accepted and returned CodexDock.Profile.beta. |
| Native launcher startup | Passed after an icon correction | Windows .NET Framework crashed converting PNG ICO frames with Icon.ToBitmap. All generated frames now use 32-bit DIB data; regression checks cover six requested sizes. The launcher displayed both adopted profiles. |
| Launcher restore | Passed for personal profile | Clicking Open restored personal Settings; the two original main app PIDs remained 13116 and 56480. |
| Registry concurrency and data isolation checks | Passed | Eight simultaneous additions retained valid JSON, distinct IDs, and at most two profiles. Read/write validation rejects duplicate or unsafe IDs, invalid/relative paths, and overlapping frontend/backend folders, including junction aliases and missing descendants. Rejected changes preserve the file. The real two-profile registry passes these checks. |
| Checkout policy unit checks | Passed | Physical folder overlap, independent roots, pending-transfer barriers, active turns/tools/children, uncertainty, and ownership preservation are covered by the persistent coordinator. Actual guarded activation and its remaining limits are recorded below. |
| Persistent ownership coordinator | Passed in local tests | Ownership and active turn/tool/child records survive a new coordinator instance. Cross-account claim races have one winner. A missing initialized ledger is rejected. A failing process proof rolls back handoff. |
| OS process-group recovery | Passed for controlled helper processes | Closing the launcher's job handle alone removes the group's name. Keeping a handle in the tracked process allows reopening the named group after the launcher-side handle closes. An orphaned grandchild remains in the group after its parent exits, and membership becomes empty after completion. No kill-on-close or resource limits are set in this prototype. |
| Signed-in account photos | Passed for both loaded accounts | Read-only account API calls returned names and photos for the default and personal profiles. The current-user ID was checked against that profile's cached auth claims. Personal custom photo differs from the login photo and is preferred, matching the Desktop source. The UI displayed both account photos. |
| Click account to open | Passed for personal account | Clicking its row restored the existing personal window. Main app PIDs stayed 13116 and 56480; no duplicate instance appeared. Open/Rename/Photo buttons are removed. |
| Launcher layout and hover rendering | Visually checked in light theme; regression checks in both palettes | Compact account picker, both real photos, full rows without initial scrolling/clipping, uniform hover, three-dot options, and themed menu were inspected. Fixture tests cover 1/2 rows and minimum width. Dark row painting is checked; the complete dark window and mixed-DPI monitor changes still need live acceptance. |
| Keyboard and opening state | Passed | Tab/Shift+Tab reaches the row and its options; Enter restored the personal account with main PIDs 13116 and 55400 unchanged. Opening feedback appears immediately. Alt+Space incorrectly activated the row in a live check; after correction it opened the native system menu without opening an account. Regression checks cover rows and buttons. |
| Composite avatar icon | Resource mapping corrected; visual confirmation pending | Incorrect numeric property IDs put the account label in the icon-resource field. Assignment now resolves canonical Windows property names. Live readback for both running accounts returns the correct ICO, account launch command, and display name. Native Shell extraction returns visible image data for both files. Five regression assertions cover these properties and paired clearing. User confirmation of refreshed taskbar rendering and pinning acceptance remain pending. |
| Trusted Desktop admission hook | Passed with a test reservation marker | After the user trusted the corrected definitions, all ten reported trusted with no parse errors/warnings. Desktop rejected the test prompt with “Hook blocked this message” and the probe's reservation reason at 17:41:16 UTC. The real log recorded UserPromptSubmit. The test marker was then removed. This is a gate probe, not the finished ownership integration. |
| Real local command lifecycle hooks | Passed for a foreground command | With the marker removed, the existing test chat admitted a local filename-list command and completed normally. The real log recorded UserPromptSubmit, PreToolUse, PostToolUse, and Stop, with matching turn/tool identities. The command's canonical hook name was Bash. Approval waits, background commands, resumed work, and child lifetime coverage still need verification. |
| Window process identity | Passed in a controlled hidden-window check | Captured windows include the kernel process creation time. A matching PID with a changed or missing creation time cannot receive window actions or Quit. This prevents using old snapshots as identity; broader runtime recovery acceptance remains incomplete. |
| Current account limit | Two | The user set the current maximum to two. Both available distinct accounts are in use; a third profile is refused. |
| Full handoff and crash recovery | In development | The broker and ownership UI are connected in the launcher preview. Complete command coverage, production qualification, and a two-account Desktop handoff demonstration remain incomplete. |
| Terminal-turn reconciliation | Passed in the beta fixture | Fresh typed turn metadata cleared the exact completed turn whose Stop hook was missing, with a matching ledger revision and verified profile-holder identity. The unavailable session marker and all other barriers were preserved. |
| Foreground sandbox enrollment | Passed in the beta fixture | The real inspector reported AppContainer=1. The outside broker separately enrolled the command, persisted tracking, proved its native job empty, and released the retained reference. |
| Native approval routing | Passed for one escalation | PermissionRequest ran, the user confirmed clicking Approve, and the inspector completed outside the AppContainer. A live waiting-state transfer attempt remains outstanding. |
| Yielded command and child recovery | Passed outside the AppContainer | A real beta command returned session 47527. Its exact probe/child PIDs survived fixture broker shutdown and appeared in the recovered native job. Release led to kernel-empty and a persisted released reference. AppContainer=0 was reported; sandboxed lifetime coverage remains open. |
| Missing command-completion hook | Passed for the enrolled yielded command | After native-empty proof was persisted, the exact typed saved command reported completed. A revision-fenced transaction cleared only that tool marker, preserving the unavailable session marker, owner, and eight released command records. |
| Sandboxed yielded command recovery | Passed in the enrollment fixture | Session 55930's exact probe and child reported AppContainer=1 and survived abrupt termination of the verified fixture broker. Its replacement recovered both native members. Release reached persisted native-empty and saved-item completion; nine commands are now released, with owner and unavailable session marker preserved. |
| Native harness ownership path | Passed in controlled integration | The normal broker requires no enrollment executable, returns no command rewrite or approval decision, retains checkout conflicts and activity barriers, and preserves unresolved legacy state on restart. The enrollment factory is explicit in development callers only. |
| Native per-account activity connection | Verified read-only against both running windows | Separate native app-tools pipes were matched to main PID and creation time. The C# reader observed beta's existing test chat as idle in its dedicated workspace and this default-account implementation chat as active. No message, model turn, command, approval response, or new server was sent/started. UI activity is not descendant-completion proof. |
| Creation-time process tracking | Controlled checks and an earlier-build Desktop cold start passed | Seventeen checks verify initial membership, immediate descendants, parent exit, observer-handle closure, exact retained-object recovery, normal completion, Unicode arguments/environment, and invalid-launch refusal. A user-authorized beta cold start on Desktop 26.1201.5006.0 preserved native sandboxing, a yielded command/child and native approval. This qualification-only source had no closed-admission provenance; it cannot be promoted into production tracking. The newer Desktop build still needs full workflow acceptance. |
| Native startup fence and ownership broker | Controlled integration passed | Twenty-four fence checks and twenty-seven broker checks cover guarded creation, immutable infrastructure sealing, checkpoint failure, peer identity, an actual post-turn descendant, authenticated SessionEnd, terminal metadata with fresh kernel proof, source/revision fencing, ownership transfer and former-owner denial. Schema-3 migration retains owners, pending handoff and legacy barriers. Actual hook setup/startup is activated; complete live handoff remains unverified. |
| Guarded startup journal and Dock restart | Controlled integration passed | Twenty-two checks cover closed-start admission, startup without a binding-lock deadlock, duplicate refusal, recovery before and after the first command, a living child across observer restart, immutable saved infrastructure, changed runtime/PID/guard rejection, durable guard loss and missing initialized journal rejection without ownership reset. The managed controller uses this producer after explicit setup. The earlier source checkpoint passed all 517 checks and the native process-group probe. |
| Managed hook setup and native trust reader | Controlled checks and native read-only transport passed | Forty-six checks cover preparation without activation, immutable helper bytes, preservation of unrelated settings, changed-file refusal, idempotent install/backups, exact loaded definitions, effective trust revocation, feature overrides, malformed/unavailable/large/timed-out metadata and scoped removal. The reader also returned enabled hook metadata from both actual account homes without starting a turn or changing trust. The user subsequently reviewed the exact definitions and reopened both accounts; complete live acceptance remains outstanding. |
| Actual managed activation and window restore | Activated; restore regression fixed and confirmed | After human review and account reopening, both profiles exposed fresh creation-time native sources and all twenty exact definitions verified trusted. The guarded restore branch initially used raw HWND visibility, which left the reopened Electron view frozen. It now requests Desktop's per-profile activation. Close/restore, minimize/restore and a second close/restore preserved both main PIDs/creation times without duplicates; the user confirmed the whole beta view and controls were responsive after installing the fix. Restarting only Dock recovered both native connections with no setup blockers. All 563 checks and the native process-group probe passed; full live checkout handoff remains outstanding. |
| Native terminal-session handling | Fixed in controlled integration; installed | Authenticated SessionEnd now clears only its session's model markers, including ephemeral sessions with no stored history. It preserves unrelated turns, tools, approvals, children and native process barriers. Stop/Interrupt still require terminal metadata. Missing metadata now produces an ownership-view diagnostic instead of silently appearing to be ordinary work. The full batch passed 572 checks and the native process-group probe; the final diagnostic refinement passed 26 turn, 29 checkout and 27 native broker checks. Five development-controller checks keep qualification and actual managed sources distinct. |
| Actual pending-handoff admission | Passed in the guarded beta account | A request from beta to default preserved the beta owner while unresolved activity remained. Complete was rejected. A new inspector invocation in the existing beta test chat was denied by PreToolUse before PowerShell started. The request was cancelled normally; no ownership was transferred and both account roots stayed alive. Native delegated sends can bypass UserPromptSubmit, so this establishes execution blocking, not universal model-start blocking. |
| Actual sandboxed lifetime across Dock restart | Passed for survival; final completion remains blocked | Native session 19340 yielded while its inspector parent and child both reported AppContainer=1. The model finished; both exact PID/creation identities remained in the original guarded native group across restarting only Dock and hiding beta. A unique release file let them exit normally, after which beta was restored through native activation. Both account root identities remained unchanged. The retained command marker still cannot reconcile because a later-started persistent MCP server keeps the source-wide kernel fence nonquiescent. |
| Isolated byte-preserving harness relay | Private transport qualification | The pinned core initializes through a byte-preserving relay with generation-bound read-only snapshots. Later actual Desktop evidence and observer limitations are recorded below. This is not complete handoff qualification. |
| Desktop relay bootstrap adapter | Development adapter qualified with a private core only | The running beta Desktop, host and core are unpackaged and have no registered-core/package flags. Current source inspection confirmed that a generic override omits MCP launch-directory arguments. The adapter restores only the observed bootstrap shape, rejects policy/runtime/environment drift and preserves account/IPC values. Forty-two focused relay checks passed. A private pinned core initialized through this adapter, reported a loss-free generation-bound snapshot and exited with code 0; both real account processes and the real beta core remained unchanged. No model/tool ran. Actual Desktop propagation, native sandbox/approval behavior and descendant/provider completeness remain unverified. |
| Explicit beta relay startup and recovery | Implemented; corrected launch observed | Schema-2 startup records immutable helper/reference identities and a unique snapshot location; schema-1 native sources stay valid. Source tampering blocks admission and persists loss while preserving ownership. The 605-check regression batch and native process-group probe passed; focused startup/recovery checks passed 37, with seven Python source-selector checks. The user manually quit secondary before launch changes; primary remained open and hook trust was unchanged. |
| Actual relay launch and normal-path recovery | Policy correction opened Desktop; observer coverage lost | The first selector attempt failed at organization-policy startup and was disabled. After manual Quit, normal native startup recovered. A native-vs-relay reproduction identified rejected policy-control invocations. The corrected helper passed both exact policy modes, then successfully opened the actual secondary window. One existing-chat inspector completed with exit 0, AppContainer=1, alreadyInJob=true and enrolled=false. Its observer rejected notification exclusions and a large record, so this run cannot establish complete activity coverage. |
| Streaming observer correction | Actual startup, sandboxed lifecycle and native approval observed | Sixty-four relay checks pass, including exact forwarding of eight-MiB records and independent model/tool/approval lifetimes. Private qualification passed all 75 pinned exclusions and native policy/history reads. The replacement opened secondary with no observation loss. Live snapshots captured the authorized existing-chat model/command start and completion; the inspector exited 0 in AppContainer=1. A native approval wait was captured; after the user clicked Allow once, its command exited 0 in AppContainer=0 and native approval/command/model activity all cleared. Provider completeness and handoff remain unqualified. |
| Unpolled yielded command through actual relay | Native session lifecycle passed; whole-profile idle still blocked | The fresh sandboxed fixture and child both reported AppContainer=1 and matched exact PID/birth identities in the verified profile job after the model ended. Native session 27250 was not polled. A unique release file allowed normal exit; native item completion arrived, and a read-only history read confirmed command exit 0. The relay had no active items or lost observation. A later-started creative-production MCP Node/console host remains in the raw kernel fence, so these results do not authorize handoff or erase the retained ledger markers. |
| Ownership controls | Passed in controlled integration and rendered layouts | Light/dark views display owner/activity and target selection. Request/cancel/complete/revoke operations use broker IPC; stale UI state cannot bypass fresh readiness or native-idle checks. Managed admission is explicitly activated locally; unresolved native activity still blocks completion. |
| Historical descendants after account restart | Passed in controlled native-process integration; not installed | An old root exits while its child remains alive. The replacement root's own job is quiescent and its logical idle callback is a fixture, yet a real handoff transaction refuses transfer. Normal child exit allows a durable exact-job drain checkpoint; the checkpoint survives Dock restart and then permits the controlled transfer. Missing observers remain unknown even if the old job name is empty. Exited handle holders are rejected. Graceful observer disposal saves positive empty-group evidence without changing ownership. This does not qualify actual Desktop handoff or reconcile existing old generations lacking proof. |
| Effective workspace admission | Passed in controlled protocol/ownership integration; not installed | Current native settings take precedence over a chat's initial folder. Pending/failed/overlapping changes block work until confirmed. A folder change during admission preserves the reservation and denies forwarding. An actual ownership conflict in the current folder blocks a turn even when history and fallback point elsewhere. Alternate resume sources are represented only by presence and remain unqualified. Complete workspace/environment/provider coverage and actual Desktop handoff remain unfinished. |
| Provisional new-chat admission | Passed in controlled protocol and native IPC integration; not installed | Startup reserves the physical checkout before a native chat ID exists. Matching reply/event evidence binds the actual ID in either order; its first real turn uses separate admission. Pending startup blocks handoff and survives coordinator restart. Lost acknowledgments retry only metadata, and replay after transfer cannot reclaim ownership. Native IPC rejects foreign peers/generations, mismatched checkouts and model-binding misuse. Actual Desktop new-chat behavior and complete live handoff remain unqualified. |
| Active-turn input admission | Passed in controlled protocol and native IPC integration; not installed | Explicit steering pins the previously admitted running turn and its original checkout, even when future settings select another account's folder. Each input has a durable barrier until its exact reply binds; model completion before that reply does not create an idle gap. Pending handoff blocks new steering. The older turn/start input path is supported only with matching active/future folders and no override. Actual Desktop steering and complete workspace/provider coverage remain unqualified. |
| Actual native command-job inspection | Separate sandbox job observed; completion not qualified | One existing-beta-chat self-inspector exited 0 in AppContainer 1. Its immediate job reported 0x2000 with kill-on-close and no breakaway, and three members. The persistent MCP host was outside that command-job snapshot. The relay later had no activity or observation loss, while the verified profile fence still retained the same MCP host and console. No native job handle was retained or policy changed. Outside-sandbox and durable native completion/provider proofs remain unfinished. |
| Actual native cleanup after parent exit | One sandboxed scenario observed; completion contract unqualified | Exact parent/child PID and creation identities were pinned through query/synchronization handles. Both self-inspections reported AppContainer 1, 0x2000, no breakaway and the same five-PID snapshot. The parent exited normally; its child was initially alive, then exited 0xFFFFFFFF within three seconds before a child release and without a normal-completion marker. This is consistent with native harness cleanup; no job handle was retained and Dock issued no termination request. The command/model finished and the relay cleared; persistent MCP host processes still block the profile-wide fence. |
| Persistent-provider metadata | Actual .NET and Python observations agree; write-confinement proof unfinished | The remaining MCP host uses a state directory outside the beta checkout, currently absent, rather than the isolated beta home. The new bounded read-only .NET reader pins process/image/script identities, selects three root values and two presence-only injection indicators, and rejects changed or unsupported state. Eleven native fixture checks pass, including Unicode, secret omission and live changes. Loaded module identity, filesystem namespace safety and complete provider/harness coverage remain unqualified; no process was exempted. |
| Multi-chat provider startup and offline audit | Native fixture passed; no idle exemption established | Two ephemeral signed-out chats returned connected catalogs and matching startup events. The unfiltered run observed four fixture processes with zero tool calls; catalog entries do not identify process lifetimes. Offline REA completed with partial semantic coverage. The inspected provider awaits its own successful writes but can continue after client timeout/disconnect and exposes no global drain API. Handoff remains blocked on uncertain work. Details and retained Evidence identity are in `harness-integration.md`. |
| Handoff from a stopped account | Controlled integration passed; companion deployed | Twenty-two process/broker checks require every generation's exact empty-group proof, preserve lifecycle barriers, refuse missing observers, refresh both accounts' trust, exclude concurrent managed launches and reject stale shutdown proof after reopen. Six UI checks distinguish source eligibility from destination readiness in both themes. The installed personal profile has unresolved historical generations; actual Desktop shutdown/handoff remains unqualified. |
| Windows restart lifetime recovery | Native reader and controlled integration passed | Thirty-nine checks cover the matching-installation boot-sequence/uptime contract, serialized sampling, missing/corrupt data, old incomplete startups, current native generations, exact older-command identities and independent terminal metadata. All 943 checks and the process-group probe passed. A physical Desktop restart has not been tested; no old activity is declared terminal from a restart receipt alone. See `restart-recovery.md`. |
| Resource use and priority | Partial observation | A read-only 30-second sample captured both running profile trees with stable creation identities. Both main processes and both app-server processes were Normal priority. Controlled idle/active one-profile and two-profile cases, launcher overhead, and open times remain outstanding. |
| Runtime update detection | Extended and checked | Package discovery now validates Desktop and latest primary-runtime package identities; launch checks hash both app.asar and codex.exe plus any recognized CLI override. Core-only changes no longer pass the old bundle-only check. Existing account processes are not terminated. |

The [provider write-fence fixtures](provider-write-fence.md) additionally tested
a pinned Node parent/detached child, the actual provider's local board, and
native MCP startup in two signed-out disposable chats. The separate-stream
wrapper connected normally; pinned process handles observed native shutdown
with exit code 1, without graceful exit receipts. An intentional hard-link
counterexample reproduced an outside alias write, so this is not general path
confinement. These are development probes, with no installed profile changes
or process exemptions; they do not add to the product regression count.

The machine-lifetime checkpoint passed all 943 regression checks and the
native process-group probe. Its focused restart/command-recovery batch passed
39 checks. Build/log evidence is in `artifacts/machine-lifetime`. Native reader
observations matched the qualified build and returned boot sequence 67;
Kernel-Boot event 20's preceding boot ID was 66. This is layout corroboration,
not completed actual restart acceptance.
The companion executable/config was deployed from that tested build. Its
broker published a new PID/creation-bound endpoint; both account roots and
both persistent cores retained their exact identities. Initial witness
capture covered all seven installed native generations on boot sequence 67,
with zero ended receipts. The native startup journal format and trusted
helper registrations were preserved. Deployment evidence and the previous
companion backup are in `artifacts/machine-lifetime/deploy-20261215-124949`.

The stopped-account handoff checkpoint passed all 904 regression checks and
the native process-group probe. Its focused broker/process and ownership-view
batches passed 22 and 43 checks respectively. The current installed runtime
also matched the pinned compatibility check. Build/log evidence is in
`artifacts/stopped-account-handoff`. This does not qualify running-account
provider completion or reconcile the installed profile's historical records.
Only the companion executable/config was then deployed from that build. The
new broker published its own PID/creation-bound endpoint, the deployed program
hash matched the build, and both existing account roots and their two
persistent backend processes retained their exact PID/creation identities.
Hook registrations and frozen helper components were not replaced. The local
deployment report and previous companion backup are under
`artifacts/stopped-account-handoff/deploy-20261215-121719`.

The historical-lifetime source checkpoint passed all 738 regression checks and
the native process-group probe. Nineteen checks specifically cover historical
account generations; the broker also refuses a logical idle callback lacking
historical lifetime coverage. The environment denied process-event subscription,
so the existing periodic discovery fallback ran. Final handoff still reads
fresh kernel state; elapsed time does not release ownership. The local build
and log are in `artifacts/historical-native-lifetime`.

The subsequent effective-workspace checkpoint passed all 770 checks and the
native process-group probe, including 32 new workspace checks. Its build/log
and the selected protocol schema hashes are in
`artifacts/current-workspace-admission`. Fresh read-only checks confirmed both
account roots and Dock still have their original PID/creation identities and
the installed Dock hash is unchanged.

The provisional new-chat checkpoint passed all 808 regression checks and the
native process-group probe. This includes 32 creation checks and 48 native
broker/fence checks. Schema 6 preserves pending model admissions from schema 5
and adds typed provisional creation records. Build/log evidence is in
`artifacts/new-chat-admission`. These development builds have not replaced the
running Dock or its immutable trusted helpers.

The subsequent active-turn checkpoint passed all 836 checks and the native
process-group probe, including 26 active-turn and 50 native broker/fence checks.
Its local build/log are in `artifacts/active-turn-admission`. No gate/binder was
activated in either account. Full live handoff remains unqualified.

The provider-metadata checkpoint passed all 847 checks and the native
process-group probe. The eleven new checks exercise a separate controlled
process, and a read-only probe also matched the actual persistent host's
settings. Evidence/build logs are in `artifacts/provider-metadata`; the earlier
independent namespace/environment observation is under
`artifacts/desktop-relay-current`. This metadata component is not an idle proof
and has not been installed over the running launcher.

## Launch settings being tested

The original default profile is left intact. New profiles use separate paths
for `CODEX_HOME`, `CODEX_SQLITE_HOME`, `CODEX_ELECTRON_USER_DATA_PATH`, and
`--user-data-dir`.

The installed JavaScript bundle contains an explicit app-data path override
for `CODEX_ELECTRON_USER_DATA_PATH`. This is a shipped-artifact observation,
not a published support contract. The launcher must detect runtime changes
and revalidate compatibility.

The installed package was OpenAI.Codex 26.1201.5006.0; its application manifest
names `app/ChatGPT.exe`. The inspected app.asar declares application version
26.1201.41126, SHA-256
`3637cf86f724b539ba16b15e633e7f509426eaef9924a9afae46060a4cd48094`.
The tested core reported `codex-cli 0.174.0-alpha.17`.

## Runtime compatibility boundary

### Handoff activity display on 15 December 2026

Native broker status now includes each profile's fresh kernel activity snapshot.
The checkout window distinguishes missing process evidence from recorded idle
activity, shows the number of unverified account processes, and disables
completion while that process blocker remains. An older native broker with no
snapshot is displayed as unknown. These are display observations, not handoff
authorization: the ownership transaction still rechecks the kernel, native
harness, historical lifetimes and activity barriers.

The full regression suite passed 857 checks plus the native process-group
probe. The focused checkout integration suite passed 37 checks in both palettes, and
the native broker/fence suite passed 52 checks. New coverage includes a real
descendant observed over broker IPC, unavailable/missing snapshots, and an empty
display snapshot that cannot override a failing transaction proof. Light and
dark blocked-state renders were inspected. No running account was restarted
or process exempted from the fence for this change. Persistent provider
classification and the complete live handoff demonstration remain unfinished.

### Desktop update on 13 December 2026

Windows registered Desktop `26.1209.5187.0` and primary runtime
`26.1210.742.0`. The launcher pins were updated after inert bundle inspection
confirmed the explicit Electron data override, its application before the
single-instance decision, and preservation of isolated `CODEX_HOME` during
environment loading. The launch baseline is now:

- Desktop: `OpenAI.Codex_26.1209.5187.0_x64__2p2nqsd0c76g0`.
- Primary: `OpenAI.CodexPrimaryRuntime.v26-1210-742-0_26.1210.742.0_x64__3k8sg7r9htsxt`.
- Bundle SHA-256: `36acca2d6950ab55fdd3bc3ece373d034cc931fb5ec219c0e454a41a9d9a1c27`.
- Core SHA-256: `1b282960b16ec4295ca060ea1dd3f7db6825f6d4c5f030c8e63fb78ab717c418`.

The saved beta-only relay qualification selection belonged to the old runtime.
It was archived locally with a `.disabled-20261213` suffix, preserving its
contents, so normal official startup could proceed. The managed-mode marker
and installed hook definitions were preserved. A native read-only hook query
returned all ten definitions enabled/trusted with no errors or warnings.
Cold-start metadata exceeded the former 3.5-second budget; the bounded
readiness budget is now 15 seconds and timeout still blocks admission.

The deployed launcher returned exit code zero from beta opening. Two account
main processes then existed: original default PID 34988 with unchanged
creation time, and beta PID 8932 using its own Chromium data argument. The
registered-package/asset preflight passed in 2008 ms; 16 compatibility checks
and 46 managed hook setup/trust checks passed. Only the launcher and its
configuration were deployed. This qualifies launch on this installed build;
it does not qualify checkout handoff or the broader native tracking workflow.

### Desktop update on 11 December 2026

Windows registered Desktop `26.1209.2433.0` while the running Dock binary
still carried the earlier bundle baseline. Its launch refusal was an actual
compatibility mismatch. Inert inspection of the new installed bundle confirms
the explicit Electron user-data override, its use before the single-instance
decision, and preservation of the isolated `CODEX_HOME` during environment
loading. The new launch baseline is:

- Desktop package: `OpenAI.Codex_26.1209.2433.0_x64__2p2nqsd0c76g0`.
- `app.asar` SHA-256: `ead6ccb138cbe9a7146cd69323eb8a3cef3b51784d45e708f7517fde2084f3e9`.
- Bundled core SHA-256: `583d607f3edbd96a29623ee14758594b3108965332513b951be53d03cd7d1f22`.
- Primary-runtime registration remains `OpenAI.CodexPrimaryRuntime.v26-1209-1414-0_26.1209.1414.0_x64__3k8sg7r9htsxt`.

The sixteen compatibility checks passed, and live registered-package/asset
preflight passed in 1622 ms. Opening the existing beta profile through the
updated launch path returned successfully in 2105 ms at process discovery;
this is not a measurement of full UI readiness. Both account main processes
then existed, with the original default PID and creation time unchanged.
Read-only inspection of beta's actual app-server environment confirmed its
dedicated `CODEX_HOME` and `CODEX_SQLITE_HOME`; its parent Desktop also had the
dedicated Electron data override and Chromium user-data argument. The beta
cache's core bytes matched the new bundled core. A native read-only observation
found its existing test chat idle in the dedicated beta workspace.

These observations qualify this launch configuration. They do not requalify
production checkout handoff, sandbox command tracking, approvals, or every
native lifecycle against the new runtime. Those remain separately gated.
The previous runtime and workflow observations below retain their original
scope and do not establish acceptance of those features on this update.

A subsequent restore attempt encountered incomplete process details during
WMI enumeration. Discovery now retries the entire snapshot twice, 100 ms
apart, before refusing launch. It does not discard unidentified processes or
relax the two-account limit. The installed launcher is built from checkpoint
`6b67404` with the runtime pins and discovery retry; unfinished native ownership
integration in the working tree is excluded from that launcher build.
That release passed all 437 checks and the native process-group probe. Its
installed binary hash matched the staged executable. After Dock restarted,
the installed executable's beta restore returned exit code 0; exactly two
account main processes remained with the same PIDs and creation times.

### Earlier runtime baseline

The two running app servers used different executable paths: the bundled core
and a per-user cache copy. Both were 377861936 bytes, reported
`codex-cli 0.174.0-alpha.17`, and had SHA-256
`c1ef067ded4f73a84d01bef762949b2003e0d69a12d08397b362b343c199d20a`.
Path differences alone therefore did not establish a version mismatch.

The launch guard previously checked only `app.asar`. It now also checks the
bundled core bytes, registered Desktop package
`OpenAI.Codex_26.1201.5006.0_x64__2p2nqsd0c76g0`, and latest primary runtime
`OpenAI.CodexPrimaryRuntime.v26-1209-1414-0_26.1209.1414.0_x64__3k8sg7r9htsxt`.
Optional `CODEX_CLI_PATH` and `CODEX_APP_RUNTIME_CLI_PATH` overrides must resolve
to an existing absolute file with the same known core hash; Dock does not clear
or rewrite rejected overrides. Content-identical copies are accepted without
trusting a cache-directory name. Installed package discovery and byte checks
are read-only. Only the owned package-query helper is stopped if it times out.

Sixteen targeted checks cover known/missing/changed assets, a core-only update,
a content-identical copy, optional and changed overrides, and changed/missing
package registrations. A live read-only inspection matched the installed
baseline in 1789 ms without opening or closing either account. This is a
compatibility preflight duration, not a window-open measurement or qualification
of production checkout tracking. These pins do not cover arbitrary remote or
frontend-configured custom backends; those remain outside the verified setup.

## Resource observation

`RuntimeMetricsProbe.exe --sample 30 <label>` records existing registered
profile trees without launching, quitting, reprioritizing, or configuring an
account. It reads the registry directly through an existing read-only file
handle, avoiding the store's create/recovery path. PID plus creation time is
checked for roots and collected processes. Toolhelp enumerates parent edges;
PSAPI supplies targeted private/working-set counters. The sampler excludes
itself and its descendants. Optional exact companion PID/creation ticks add a
separate companion group for a future launcher-overhead measurement.

A 31-snapshot observation on 10 December 2026 spanned 30.031 seconds on 16
logical processors. The default account was serving this implementation chat;
the beta account's workload was not independently classified as idle. These
are current-session observations, not the required controlled idle/active
benchmark matrix.

| Observed profile tree | Processes | Mean machine CPU | Mean private memory | Mean working-set sum |
| --- | ---: | ---: | ---: | ---: |
| Default | 37 | 1.029% | 1844.0 MiB | 2053.5 MiB |
| Beta | 36 | 0.003% | 2621.2 MiB | 2757.6 MiB |

All root identities matched throughout, no metric reads failed, and no new
unmatched CPU intervals appeared after the initial baseline. Both frontend
main processes and both known app-server processes were Normal priority.
Helpers in both trees included Normal, AboveNormal, and Idle classes chosen
by their existing runtime; Dock did not change those priorities. Equal
priority does not imply equal resource consumption.

CPU percentages are normalized across the 16 logical processors and weighted
by actual interval duration. Memory is summed across the observed parent tree;
working sets can double-count shared pages. Detached processes and work in
shared services can be missed. CPU in processes absent from either interval
endpoint is omitted, and the launching shell/infrastructure can remain in the
observed tree. These counters are never an ownership or native-idle proof.

An initial WMI sampler consumed 11.406 CPU seconds and was rejected as too
intrusive for reporting. The native snapshot version consumed 0.578 CPU
seconds over this observation, separately from the reported profile values.
Raw metadata and its aggregate remain in the local research directory,
excluded from the preview package. Raw-sample SHA-256:
`599e7bfb3ea13d048f48c80148112fafdd1b72646d3fe91bbc2f0cd4f8b418d5`.

## Important implementation findings

Use the app's normal launch path with the same profile arguments to restore a
running window. Merely showing its native HWND did not immediately refresh
the conversation in the probe. Do not equate window visibility with a
responsive, restored app.

Quit is distinct from Close. The current shell exposes Quit ChatGPT as
Ctrl+Q; its application menu is rendered in the app rather than exposed by
GetMenu. The prototype checks foreground ownership before sending that
accelerator and must confirm process exit afterward.

Windows system overlay icons occupy the right side. The avatar is composed
into the main icon on the left, while each profile receives a distinct
window AppUserModelID. Profile photos and generated icon files stay local.

## Process tracking limitations still to resolve

Windows jobs retain descendants even after a parent exits, unlike a fresh
parent-PID tree scan. See [Windows job objects](https://learn.microsoft.com/en-us/windows/win32/procthread/job-objects).
The external exec-server prototype does **not** cover Desktop's local command
path. A 300-second monitor covered two real tasks with timestamp progress, but
the server job retained one member and reported no busy samples. The observed
local chain was PowerShell -> codex `--__codex-windows-mxc` -> app-server, rather
than the external exec-server. The earlier, shorter observation ended before
its task began and is not evidence of coverage either way.

Process records now carry an execution-scope field. The external-server scope
and old records without a scope cannot supply coverage or idle proofs. No code
currently produces the validated local-command scope, so checkout handoff stays
disabled. Real normal/background commands, orphan descendants, recovery, and
approval waits must be demonstrated before enabling it. This prototype sets
no CPU, RAM, or priority limits.

Window visibility/name events use a native monitor. WMI process-event
subscriptions are denied in the tested non-elevated session, so process
discovery falls back to five-second polling. Its event-subscription tests are
explicitly skipped in this environment. This UI monitor is not a handoff idle
proof. Account/photo requests no longer delay window-status updates.

## Hook command invocation

The Windows PowerShell call form is `& 'executable path' 'argument'`; apostrophes
inside each value are doubled. A real subprocess check covers spaces,
apostrophes, and Unicode. Hook input is read as UTF-8 and response JSON escapes
non-ASCII characters to survive legacy PowerShell stdout transcoding. These
checks validate invocation mechanics, not Desktop hook coverage. Changed hook
definitions must still be reviewed and trusted through Desktop Settings.

The user completed the corrected review. A fresh backend hooks/list call and
the Desktop review UI confirmed trust. The reserved-folder prompt was blocked
inside Desktop, and a subsequent allowed foreground task produced the four
expected lifecycle events. No source or definition changes were made between
trust and those real tests. The probe logs only event, session, turn, cwd, tool
name/identity, and observation time; no prompts, commands, or credentials.

## Local sandbox enrollment investigation

Schema-only observation of the real Bash hooks found a `command` string input
and a string response, with no structured OS process identity in that sample.
Only field names/types were added to probe logging, not their contents.

A read-only helper launched by the personal Desktop task reported
`appContainer=1` and `alreadyInJob=true`; its actual tool output was inspected.
The non-sandbox control reported `appContainer=0`. An initial enrollment
attempt reached the helper but its folder guard used redirected AppContainer
Local AppData. Passing the physical test workspace explicitly fixed the guard.

Both named and unnamed enrollment tests then exited zero inside the real
AppContainer and verified membership of their temporary PowerShell parent and
helper in an additional job. The job had no limits or termination policy, and
the parent retained a duplicated handle. This establishes that nested shell
enrollment is possible without changing sandbox settings.

An outside observer then duplicated the sandbox shell's retained handle and
verified shell/helper membership. Named lookup failed with error 2, while
direct handle duplication succeeded. The real task's membership changed from
two to four, then three, then zero; another member was briefly observed after
the parent exited. This does not establish that the intended eight-second
child survived for eight seconds: the outer sandbox can end its descendants.
The controlled non-AppContainer fixture did retain the exact child after its
parent exited and reached kernel-empty after its timed completion.

Recovery was tested in a separate process. The first observer duplicated a
passive job handle into the verified personal Desktop main process, wrote the
descriptor, acknowledged enrollment, and exited. A new observer recovered the
same group after the real sandbox task finished, read kernel-empty, recorded
completion, and released that reference. Reusing the stale descriptor failed.
The profile main process was not assigned to the command job; both account
main processes survived. The control recovered while four members were still
active, then waited for zero. Wrong creation identity, active cleanup, and
different-job cleanup are rejected in the controlled helper tests. These
probes impose no resource limits or termination policy.

Those feasibility probes did not complete admission, approval, background-shell,
or recovery integration. The newer broker/ownership UI is described below;
production tracking remains disabled pending the remaining live checks.

## Command rewrite probe

The [hook contract](https://learn.chatgpt.com/docs/hooks) supports replacing a
Bash command through `PreToolUse` output. This installed Desktop/backend pair
was tested directly with one harmless, nonce-bound `Write-Output` sentinel.
The trusted probe reported its rewrite, and the actual tool output contained
only the rewritten sentinel, not the original. The real task completed
normally with matching lifecycle events at 22:37 UTC. The arming marker was
removed afterwards. The development hook rewrites only an exact sentinel in
the dedicated beta fixture; general commands remain unchanged. This test
does not yet prove enrollment of a rewritten real command or preservation of
native approvals.

## Profile data identity checks

The registry is validated before reads and before committing mutations. Its
own mutex key uses the physical registry directory, including through junction
aliases. Planned data paths resolve the nearest existing physical ancestor;
unsupported or inaccessible identities are rejected. Default backend and
known frontend locations remain reserved even before default adoption. The
normal frontend path follows inert text in the validated bundle's bootstrap;
the MSIX LocalCache equivalent is also reserved conservatively. Ambiguous
Win32 trailing-dot/space directory forms are rejected. These are configuration
checks, not a filesystem sandbox against later external directory changes.

## Earlier automated checkpoint and native observations

Native connection observations are retained privately in
`native-harness-connection-dcd50bcfd4304c44b48f765653084dd9/observations.json`
under the local research directory, SHA-256
`08c38a12a22bbefe422e3f312eeec50a9b46477b8ba96b3ca62daa70dd425ba1`.
They identify the original default/beta main processes by PID and creation
time, record `active`/`idle` respectively, and explicitly set descendant
completion qualification false. These are point-in-time observations.

The isolated real-core relay evidence is
`harness-relay-qualification-fd682319df6e47a6b31f3a23b5762a64/summary.json`.
Its empty loaded-thread result belongs to a fresh diagnostic home, not either
running Desktop account.

A separate passive job-membership feasibility run is recorded in
`native-containment-9c55f04819ac481faf25325f49d880bd/summary.json`.
The real core executed bounded inspector commands normally; the observer saw
their exact native process IDs in an outer group with no configured quotas,
priority changes, or kill-on-close policy. The core returned to a sole-member
snapshot and exited normally after stdin EOF. Both requested policy cases
reported AppContainer=0 in this fresh diagnostic home, including workspaceWrite.
This does not qualify Desktop sandbox behavior, atomic startup coverage,
orphaned-descendant coverage, approval waiting, or handoff. No sandbox setup,
account-home copy, authentication request, or Desktop process change occurred.

At this earlier checkpoint, `build.ps1 -Test` passed 437 checks, plus the
controlled job-object helper probe. The latest count is recorded at the top
of this file; the following limitations describe that earlier checkpoint.
Seventeen creation-time launch/recovery checks cover native process/descendant
membership, normal completion, observer closure, exact retained-object identity,
and environment/argument fidelity. The
normal Desktop launcher still uses its existing launch path; its launch settings
are shared with the separate cold-start qualification tool to avoid divergent
profile configuration.
Thirty-one native Desktop connection checks cover strict metadata parsing,
privacy, wrong-host/chat rejection, process creation identity, native pipe peer
identity, read-only request shape, and bounded frames. Twenty-six additional
relay checks cover the isolated transport experiment; they do not qualify
Desktop attachment or production handoff.
Sixteen native harness integration checks verify the normal broker's
helper-free startup, unchanged commands, absence of an approval decision,
cross-account prompt/tool blocking, lifecycle persistence, fresh-proof handoff
gating, and retention of unresolved legacy reservations. The enrollment
experiment's tests use its explicitly named fixture factory.
Six separate Python checks validate preservation, idempotence, scoped removal,
concurrent-edit refusal, fixture path restrictions, and quoting for hook setup.
UI checks include both supported roster sizes, narrow row widths, light/dark hover,
accessible activation, busy-state repeat prevention, and modifier shortcuts.
The current product limit is two accounts. Historical three-profile experiments
do not establish support beyond this limit.

## Durable command reservations

The ownership ledger now has a version-2 per-command state machine. A pending
enrollment remains a handoff barrier even after tool/turn completion. Binding
tracking verifies the retained holder's creation identity and live shell job
membership. Completion requires a fresh kernel-empty query; cleanup happens
after that proof is persisted. A one-shot cleanup claim prevents retrying a
possibly reused remote handle value after an interrupted close. Such an
interruption can leave a passive handle until the holder exits; it cannot erase
the empty proof or release an active checkout. Command text is not stored.

Nineteen additional checks cover reservation retries, changed commands,
version-1 migration preserving ownership/uncertainty, restart persistence,
active-kernel rejection, terminal cleanup, explicit transfer after completion,
and interrupted cleanup. These APIs now back the preview broker and ownership
UI; production registration and the external-exec-server gate remain disabled.

## Native completion notifications

One completion queue can receive keyed events from multiple command jobs.
Eight checks cover initial member notifications, independent job completion,
monitor wake, preserving an active command when its queue closes, and replacing
a dead queue while the command remains alive. The replacement monitor observed
completion and queried the kernel group for zero members.

The outside observer also attached a queue to a real AppContainer command job
at 22:50 UTC. It received seven notifications, including active-process-zero;
its independent membership query ended at zero. The normal Desktop task
completed with exit code zero. This confirms queue attachment works across
the tested sandbox boundary without privilege changes. It does not establish
eight seconds of natural descendant survival inside the outer sandbox.

[Windows documents notification delivery as not guaranteed](https://learn.microsoft.com/en-us/windows/win32/api/winnt/ns-winnt-jobobject_associate_completion_port).
Notifications therefore wake the monitor; they cannot supply an idle proof
by themselves. The production integration must reconcile membership on
startup, periodically while tasks are active, and during handoff. No new
resource limits or termination policy are applied. The launcher now owns the
monitor in preview mode; production admission still needs qualification.

## Enrollment broker implementation (10 December 2026)

The new command broker, read-only source transfer, enrollment helper, and
completion monitor pass controlled subprocess checks. The account picker starts
the broker in preview mode and offers a checkout ownership window. Admission
and transfer remain blocked by its explicit unverified-runtime gate.

The first 91 additional checks comprised nine host-pipe/framing checks, 42 differential
PowerShell output/exit checks, five shared-memory transfer checks, 18 complete
shell-enrollment checks, and 17 broker/hook checks. They cover malformed source
and enrollment payloads, native failures and returns, Unicode, wrong process
identity, missing acknowledgment, parent exit with a retained descendant,
monitor restart, broker replacement during work, checkout conflicts, and an
explicit denial from the actual hook subprocess when its broker is stopped.
The full run still skips WMI lifecycle events after access is denied and
retains periodic discovery. Probe builds also compile in a separate artifact
directory without replacing trusted helper binaries in `bin`.

The next 54 checks add schema-3 revocation/migration, broker handoff/status IPC,
fresh native-proof rejection, StrictMode/initial-variable preservation, and
the ownership UI. Abrupt clients, legacy clients without ACK, and a silent
connected peer are covered. A reply is consumed before normal disconnect,
avoiding Windows dropping unread buffered bytes. Repeated broker regressions
also pass. WMI event tests remain skipped after access is denied.

Seven live fixture command reservations reached persisted `released` state.
The sandbox inspector reported AppContainer=1 and an existing outer job; the
outside broker independently held the added command job and proved empty.
For native escalation, PermissionRequest was logged, the user confirmed
clicking Approve, and the inspector reported AppContainer=0. The earlier
standalone CLI failure does not invalidate this later actual Desktop evidence.
No live waiting-state transfer attempt was captured before approval.

The sandbox's FileSystem provider diagnostic persists after provider lookups
were removed from the wrapper. Its origin is unresolved. The broker also saw
two model-turn markers remain after completion: one session ended without Stop
and another completed turn had no Stop/Interrupt hook. SessionEnd now clears
only model-turn markers while preserving tools, children, jobs, uncertainty,
and ownership. A fresh standalone typed metadata read and revision-fenced
reconciliation have now cleared the other completed turn in the retained beta
fixture. Its revision advanced from 78 to 79; the unavailable session marker,
owner, and seven released command records were preserved. No hook definitions
were changed for this run, and its broker exited normally.

After the live batch, all seven command references were released. Only this
run's ten fixture definitions were removed; a fresh hook API read returned the
original ten trusted definitions, with no errors or warnings. The fixture host
exited normally and both account main processes stayed running. Production
activation, complete background/resume coverage, and the full two-account
handoff demonstration remain incomplete. See [command tracking](command-tracking.md).

## Preview packaging

`package.ps1` builds into a fresh output directory and copies only its named
program/document payload. It excludes enrollment helpers, user/profile data,
local research, and photos. The ZIP is reopened and every payload entry's size
and SHA-256 are checked against the manifest; unexpected entry counts fail.
The manifest records source commit, dirty state, whether the packager ran
checks, native harness execution, and disabled production protection.
Package builds passed under Windows PowerShell 5 and PowerShell 7. ZIP entry
names use explicit forward slashes so the older .NET Framework host produces
the same archive layout; independent archive reads verified the payload hashes.
This verifies the produced archive, not release readiness or a completed
two-account workflow. [Setup and removal](setup.md) preserve account data and
require deliberate scoped cleanup of any separately installed hooks.

## Activity reconciliation checks

Twenty-three additional checks cover exact terminal statuses, metadata-only
pagination, missing/active sessions, backend errors, malformed replies, repeated
cursors, duplicate IDs, response identity, timeout/cancellation, stale revisions,
changed source identity, preservation of other barriers, and responsive broker
IPC while a metadata read is blocked. These checks do not qualify production
runtime identity binding or every Desktop lifecycle path.

Twenty-two command-completion checks additionally cover exact saved-item
identity/type/turn/status, bounded response size, 100-ID batches, backend errors,
active/missing records, pending and still-running native reservations, missing
persisted native proof, account/source/revision fencing, preservation of
independent barriers, tool-only scheduling, and rejection of a reader mutating
its request. Live reconciliation of the yielded command advanced its fixture
ledger from revision 91 to 92 without changing the owner or eight released
reservations. Its remaining unavailable session marker was retained. The test
broker exited normally; neither account main process was stopped.

## Account photo source

Inert inspection of the shipped webview found Desktop's current-user query
at `/me`, its current-profile query at `/profiles/me`, and its preference for
the custom profile image over the login image. Read-only calls to the installed
app's default `https://chatgpt.com/backend-api` base succeeded for both loaded
accounts. These are private app endpoints, not a published support contract.
Bearer tokens stay in memory and are sent only to that API origin; photo/CDN
requests use a separate request without account authorization headers.

REA parent evidence for the selected webview entrypoint is
`ev_a277ac4d37d8d72900dc2abb707ce0f78385b1316338902cdcf315887de7aee9`,
archive SHA-256 `8b134f495f406732c14870888991317c06739df93534d17987a3dc7b5521901f`.
Its source selection and semantic limits leave unselected relationships
unknown. The specific query/avatar snippets above were also read as inert
text. No recovered vendor source, auth files, or account photos are in Git.

## Static analysis provenance

REA performed a selected package manifest analysis with evidence ID
`ev_d44e2900359a0e6238c17146c5e61fb9e19c1816d38cfa1fb2ba14b655930ddd`.
The manifest-only selection leaves the rest of the application outside its
semantic coverage. Further snippets were read as inert source, not executed.
An additional two-source REA batch returned `provider_timeout` for the larger
app-server host after 300000 ms, with partial evidence
`ev_d48924333c0dcbe038800fa27526c1fc0b81c7ffff497bfed08b0c995be4bdb4`.
It selected `.vite/build/app-server-host-66-787ffb227b13006e.js` and
`.vite/build/app-server-host.js`; other source relationships remain unknown.
The focused Windows-daemon branch observation comes from a separate inert
text read of the latter source, SHA-256
`456e424cd9fd66a37ba1501be80f8e3134d5485d6dec706ec4aaf411b1f6de54`.
The timeout was terminal and was not retried. No recovered bootstrap was run.
The archive declares eight unpacked native-file hashes that differ from the
installed companion files; the analysis recorded these contradictions and
does not establish their cause or trustworthiness.

Full local analysis and test artifacts are outside this repository under the
current user's local CodexDock research directory. No recovered application
source or account credentials are included here.
