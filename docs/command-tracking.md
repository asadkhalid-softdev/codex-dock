# Experimental command enrollment and broker integration

**Deferred as of 16 December 2026 at the user's request.** The current launcher
does not start this broker or require enrollment/hooks. This is historical
development evidence, not current setup guidance. See [progress](progress.md).

This records the experimental path for tracking Desktop's local PowerShell
commands. The normal broker now leaves execution and approvals with Codex,
without rewriting commands or requiring an enrollment helper. See the
[harness integration boundary](harness-integration.md). The old external
exec-server tracker does not cover the local path. The account picker starts
the normal ownership broker and exposes an ownership window.
Production admission and handoff remain gated off until live checks pass.
A separately registered beta fixture is used for acceptance; its scoped test
hooks do not enable production protection.

## Protocol

The following protocol is selected only by `CreateEnrollmentFixture` in tests
and development probes. It is not the normal launcher's command path.

1. A synchronous `DockHook.exe <registry> <profile-id> --broker` invocation
   connects to the launcher's local, current-user-only named pipe. Windows
   supplies the peer PID; the client also checks its saved creation identity.
   A consumption acknowledgment (or a legacy client's orderly close) precedes
   server disconnect, preventing loss of an unread buffered reply.
2. The broker checks profile readiness and atomically claims the checkout.
   A Bash invocation gets a durable command reservation and digest. Its source
   stays in an anonymous memory mapping. The replacement input preserves the
   original non-command fields and contains only an enrollment envelope.
3. The envelope launches `DockEnroll.exe`. The helper assigns its existing
   PowerShell parent and itself to an additional unnamed Windows job. It
   retains a job handle in the shell and publishes process/handle metadata in
   a fresh `.codex-dock-enrollment-<reservation>` directory in the workspace.
4. The broker verifies the helper executable, live process creation identities,
   actual parent relationship, and job membership. It retains a recovery
   handle in the selected account process and commits that reference to the
   ownership ledger before sharing command bytes with the helper.
5. A reply contains a read-only mapping handle duplicated into that verified
   helper. The helper checks the reservation and digest, reads the source, and
   returns its base64 representation to the waiting envelope. Only then can
   the original command run in the enrolled shell.
6. The monitor reconciles native job membership on startup and every second.
   Native completion notifications are hints, never empty proofs. Empty state
   is committed before the retained handle is released. Completed exchange
   files are removed individually; unknown files are never recursively removed.

There is no kill-on-close policy, resource quota, elevated helper, or change
to sandbox permissions. Stopping a broker or monitor leaves command processes
running. A timeout or lost enrollment cannot be interpreted as completion.
The ledger and exchange files contain digests and process metadata, not source.

## PowerShell behavior

The envelope uses the existing shell, without another PowerShell process.
It parses source before adding status guards so invalid source cannot become
valid through appended text. A rejected or malformed enrollment response
terminates before source execution. It restores the initial `LASTEXITCODE`
state before dispatching source.
Variable snapshots use the session's variable API directly, including under
StrictMode. They do not initialize providers through `Test-Path`.

Windows PowerShell and PowerShell 7 invoke top-level named `process` blocks
differently. The envelope preserves those host differences. Status guards also
cover early top-level returns while leaving function/nested-block returns
alone. Differential tests compare output and exit status with direct
`-EncodedCommand` execution, including native failures, recovery, explicit
exit, named blocks, early returns, syntax errors, and Unicode. These tests
cover a specific corpus; they do not prove every possible PowerShell script
has identical diagnostic formatting or introspection behavior.

## Enrollment-fixture qualifications and historical gates

This list concerns the experimental enrollment/input-rewriting path. The
normal native broker does not rewrite commands. Explicit managed hook setup
and human trust have since been implemented and exercised on the two profiles;
complete live handoff is still unfinished. The current cross-product status
and remaining acceptance checks are in [progress](progress.md).

- Replace the explicit preview gate with a validated runtime policy and
  complete admission coverage. Tests inject readiness and native-idle checks;
  they do not qualify every Desktop execution path for production.
- Extend the successful foreground AppContainer exchange to long-running,
  interactive/background, resumed, and orphan-child cases inside Desktop.
  The standalone sandbox CLI remains unavailable as an alternative acceptance
  path on this installation.
  A live yielding command and child survived broker shutdown/recovery, but that
  run reported AppContainer=0. Its missing PostToolUse marker was subsequently
  reconciled using exact saved-command status plus persisted native-empty proof.
  Other tool types and uncorrelated approval markers still need qualification.
- Preserve unrelated hooks when installing/reviewing fixture definitions.
  The fixture contract requires `permissionDecision: allow` for input rewriting;
  this is not a requirement for the normal broker's unchanged command path.
  The broker returns no decision from `PermissionRequest`; native approval and
  successful outside-sandbox execution have now been observed in the fixture.
  A live waiting-state transfer attempt remains separate from that observation.
- Qualify terminal-turn reconciliation against the production runtime/profile
  identity policy, then cover profile-process loss. The typed metadata path has
  cleared a real completed turn in the beta fixture; an unavailable ephemeral
  session remains recorded. A later prompt or timer cannot erase it by guess.
- Demonstrate conflict blocking and idle transfer inside Desktop through the
  ownership interface, then complete the release checks in the implementation
  plan. Do not mark the legacy external-server scope as validated to bypass
  these gates.

## Withheld-payload revocation and session completion

Schema 3 records the enrollment protocol and broker creation identity. A
pending reservation in that protocol can be revoked while the serialized
broker loop owns its registry. Tracking must commit before any source mapping
is shared, so the pending state proves this broker never dispatched its source.
The persisted `cancelled` state is a no-dispatch proof, not a kernel-empty job
proof. Revocation does not clear model turns, tools, children, approval markers,
uncertainty, or ownership. Running/enrolled commands cannot use this path.
Legacy reservations without this protocol remain unknown barriers on migration.

On restart, the new broker owns the registry mutex before revoking abandoned,
unshared payloads. Helpers encountering the cancellation marker fail without
executing source. The chat can retry with a new command invocation; tracked
commands remain alive and recover through their profile-held handles.

`SessionEnd` closes that session's model-turn records while preserving all
other barriers. Live evidence included a session ending without Stop and a
different completed turn without Stop/Interrupt. Neither a missing heartbeat
nor a later turn supplies completion proof.

## Terminal-turn and command reconciliation

`AppServerTurnReader` opens a private standalone `app-server` connection with
the selected backend home. Its only request methods are `initialize`,
`thread/turns/list`, and `thread/items/read`; it cannot start/resume a turn, run
a command, or trust a hook. Turn pages explicitly request `itemsView: notLoaded`,
so prompt and tool items are not hydrated by the turn read. Only exact turn identities with status
`completed`, `interrupted`, or `failed` supply terminal evidence. Active,
missing, unavailable, or unknown states cannot clear a marker. Pagination,
response identity, and schema are checked, with bounded pages and a total
15-second connection deadline. Each response line is bounded to four MiB before
JSON parsing. Stderr is drained as bytes without retaining diagnostic lines.

For enrolled commands with persisted native-empty proof, the reader requests
only their exact saved item IDs in batches of at most 100. This API includes
saved command/output fields in memory; the reader extracts only item identity,
turn identity, type, and status, then discards the response. It never writes
command/output text to diagnostics or the ledger and does not request other
chat items. An oversized response leaves the marker recorded. Only matching
`commandExecution` items in terminal `completed`, `failed`, or `declined` state
supply command completion evidence. Missing, active, unknown, mismatched,
duplicate, or unreadable records cannot clear a marker.

`TurnReconciler` reads outside the broker loop. The loop applies the result in
one ledger transaction only when the captured ledger revision still matches
and the injected runtime/profile/process identity check succeeds. Intervening
hook activity or an identity change discards the result. Terminal turn evidence
removes only exact model-turn markers. Command evidence also requires that
the same account/root/tool reservation has the known enrollment protocol and
a persisted native-empty state. Both conditions are checked again inside the
transaction. This can remove only that command's tool marker, including when
the model-turn marker has already gone. Approval markers, other tools,
children, native command records, uncertainty, pending transfers, and ownership
are preserved. Legacy/unknown enrollment and revoked-but-never-enrolled
reservations cannot use this native-empty path. Cancelling the
reader closes only its private metadata connection; it never stops Desktop.
This persisted turn history is not a global native-idle proof, and a standalone
thread status of `notLoaded` is not interpreted as idle.

The production preview supplies no metadata source until its runtime policy is
qualified. `CommandBrokerProbe --run ... --reconcile-turns` enables the reader
only for the dedicated beta fixture and exact running profile holder. A live
run advanced its ledger from revision 78 to 79, clearing the confirmed completed
turn while retaining the other, unavailable session marker. All seven released
command records and the owner remained unchanged. The probe then exited
normally; no hooks were installed or trusted during this reconciliation run.
The later yielded command's exact typed item reported `completed`, exit code 0,
and process ID `47527`. Its native-empty proof was already saved. A second live
reconciliation advanced revision 91 to 92 and removed only its tool marker;
the unavailable session marker, owner, and all eight released command records
were preserved. No hook definitions changed for that reconciliation.

## Live beta evidence

On 10 December 2026, the user reviewed ten fixture definitions in the existing
beta profile; the hook API then reported all twenty definitions trusted with no
errors or warnings. The original ten definitions were preserved. The adapter
forwards only events from the exact physical beta test workspace.

A real Desktop task invoked the read-only inspector inside an AppContainer
(`appContainer: 1`, already in a job). Independently, the outside broker enrolled
the command, committed its reference, observed kernel-empty, and released that
reference. The inspector's `enrolled: false` describes its read-only mode; it
does not describe the separate broker's enrollment.

A later command requested native escalation. The hook log recorded
PermissionRequest, the user confirmed clicking Approve, and the inspector ran
with `appContainer: 0`. Its retained command reference was also released after
kernel-empty. The pending state was not sampled before the user approved;
controlled tests cover those barriers, while a live waiting-state transfer
check remains outstanding. Sandboxed inspections emitted a FileSystem provider
diagnostic, including after direct variable access replaced `Test-Path`; its
origin remains under investigation.

## Development checks

```powershell
.\build.ps1 -Test -OutputDirectory artifacts\verify
.\artifacts\verify\DockTests.exe --test-envelope
.\artifacts\verify\DockTests.exe --test-enrollment
.\artifacts\verify\DockTests.exe --test-broker
.\artifacts\verify\DockTests.exe --test-reservations
.\artifacts\verify\DockTests.exe --test-checkouts
.\artifacts\verify\DockTests.exe --test-turns
.\artifacts\verify\DockTests.exe --test-completed-tools
.\artifacts\verify\DockTests.exe --test-harness
.\build-probe.ps1 -OutputDirectory artifacts\probes
```

The targeted tests are also included in the full test run. They create their
own temporary registry, workspaces, profile holders, and commands. They do not
edit the real profile registry, trust database, or installed app bundle.

`CommandBrokerProbe.exe` is a separate live-test host. Its fresh registry must
be outside the default `.codex` tree because profile data isolation reserves
that entire tree. Use an `enrollment-fixture-*` directory under the local
CodexDock research folder, and pass the exact beta main PID and creation ticks.
`fixture_hooks.py` prepares, installs, or removes only this run's handlers; it
never edits the trust database. Keep the reviewed hook executable immutable.
The host can restart from another build directory while preserving the original
hook-executable descriptor.

`LifetimeProbe.exe` is a separate development helper restricted to the same
physical beta workspace. `--wait <fresh-id>` starts a child and waits for it;
`--spawn <fresh-id>` returns after launching that child. The child exits normally
when `dock-lifetime-<id>.release` appears or after three minutes. Create-new,
atomically published metadata records only PID, birth time, AppContainer status,
and test mode. This lets a live observer sample a running command or orphan
without racing a short sleep. It does not enroll itself or grant permissions;
the actual Desktop hook/broker path must supply enrollment. `CommandBrokerProbe`
status includes a best-effort native member snapshot for tracked reservations;
that diagnostic is never used as a handoff or completion proof.

A real beta command returned running session `47527` after a one-second yield.
The probe and child both reported AppContainer=0. Both exact live PIDs were
present in the command job before and after the fixture broker was stopped and
restarted. Closing that broker left both processes alive. After the unique
release signal, the processes exited and the recovered monitor persisted the
eighth reservation as `released`. This validates that tested native lifetime
and recovery path, not sandboxed background coverage. No explicit escalation
parameter appeared in this particular tool call. A later exact-turn diagnostic
found its recorded policy was `danger-full-access` with approvals `never`,
explaining AppContainer=0.

The backend emitted Stop after yielding but no matching PostToolUse was observed
for this invocation, including after native completion. Its tool marker remained
a handoff barrier until exact typed saved-item completion was also verified.
Kernel-empty alone did not erase the independent tool-state record. Only the ten fixture handlers were removed afterward; the original ten
remained trusted, with no hook API errors or warnings. Both account main
processes remained running.

The user restored sandboxed permissions and repeated the bounded wait in
session `55930`. Both probe and child reported AppContainer=1, and the exact
turn recorded `workspace-write` with `on-request` approvals. The verified
fixture broker alone was forcibly terminated; both exact process identities
remained alive. A replacement recovered their native job and saw both PIDs.
After the release signal, the ninth reservation reached `released`, and exact
saved-command completion reconciled its tool marker. Revision 105 retained
the unavailable session marker and original owner, with zero tools and nine
released commands. Fixture hooks were removed and the replacement host exited
normally. Both account main processes survived. These results establish that
experimental path's tested lifetime/recovery behavior; they do not prove that
the extra layer is required by the harness integration.
