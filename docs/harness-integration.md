# Harness integration boundary

**Deferred as of 16 December 2026 at the user's request.** This document
preserves checkout experiment history. Normal launcher startup and shortcuts
do not select this integration. Do not install its hooks for launcher-only use.
See [current scope and remaining work](progress.md).

Codex already executes tools, applies sandbox policy, requests approvals, and
maintains command sessions. Dock coordinates checkout ownership between two
independent account profiles. The normal broker now returns an empty success
response for an admitted tool: it supplies no replacement command or approval
decision and creates no custom execution reservation. It needs no enrollment
executable or process-holder policy.

The existing synchronous hooks provide the admission point and lifecycle
identities for the ownership ledger. Dock continues to reject conflicting
accounts and to persist active turns, tools, approval waits, child agents, and
pending transfers. Switching execution paths must not discard old reservations
or declare their work finished. Existing native references still reconcile;
unknown state still preserves its owner.

## Evidence and limits

The [hook contract](https://learn.chatgpt.com/docs/hooks#tool-coverage) explicitly
documents that a later unified-exec `write_stdin` poll can deliver the original
command's PostToolUse. Therefore the unpolled sessions in the development tests
did not establish a harness defect. Polling, sandbox configuration, and approval
handling remain the harness's responsibility.

The [app-server protocol](https://learn.chatgpt.com/docs/app-server) offers live
thread status, approval requests, item completion, and stored turn/item reads.
The generated schemas for the installed core include those interfaces. Dock's
read-only adapter has successfully recovered exact completed turn and command
identities from saved history without resuming a chat. That avoids treating a
missing hook or elapsed time as proof of completion.

Stored history is not a complete live activity inventory. A standalone server
does not share the running Desktop server's in-memory threads. The installed
Desktop processes have no explicit listener argument; stdio is the CLI's
documented default. A fresh read-only control-socket proxy attempt still exited
without connecting. This does not prove that no integration is possible; it
means no supported attach path to those running instances has been verified.
Starting another server or resuming a copy of a chat would not establish the
original Desktop server's live state.

A focused inert read of the installed `app-server-host.js` found that its
`CODEX_APP_SERVER_USE_LOCAL_DAEMON` connection branch is explicitly guarded by
`process.platform !== "win32"`. Setting that variable is therefore not a
verified Windows attachment solution. This describes that branch, not every
possible private transport. The selected-source REA batch returned partial
evidence after the larger source reached its five-minute analysis deadline;
its incomplete graph cannot establish that an alternative transport is absent.
No installed code, runtime flags, account process, or permissions were changed
for this inspection. The source hash and partial-analysis provenance are
recorded in [validation](validation.md#static-analysis-provenance).

The connected app-tool inventory in this chat exposed only host `local` and did
not include the beta test chat. Metadata-only `read_thread` and an immediate
`wait_threads` snapshot could not resolve that chat from this connection,
reporting an unavailable `durable` host. These observations do not make those
tools a cross-account connection, nor prove that the beta chat is absent.

## Native account connection

The running accounts expose separate `codex-app-tools-<GUID>` local named pipes.
The shipped `codex-app-tools` client describes their framed JSON-RPC protocol.
`DesktopHarnessReader` now discovers the pipe owned by the exact matching
Desktop main process and checks both its server PID and kernel creation time
before sending a request. It also checks the pinned Desktop/core compatibility
baseline. A stale PID, wrong pipe peer, ambiguous endpoint, changed response
schema, foreign host/chat, missing workspace, or protocol failure makes the
observation unavailable. No account is launched or restarted by discovery.

This interface exposes only `read_thread` with `includeTurns=false`,
`includeOutputs=false`, and zero output-preview allowance. Its native request
context is an explicitly selected existing chat in that account. The default
account's context did not work against the beta window; selecting the existing
beta fixture chat returned its native `idle` status and dedicated workspace.
The same C# reader returned `active` for this implementation chat through the
default account's distinct pipe. Both original Desktop processes stayed open.
No prompt, message, approval response, authentication operation, or execution
request was sent. Returned titles/previews are discarded; the observation
contains only account/process/chat identities, workspace, status, flags, and
the observation time.

`HarnessConnectionProbe.exe <profile-id> <context-chat-id> <target-chat-id>`
is a development-only read of that connection. It reads the existing profile
registry without changing it. The private protocol remains compatibility-pinned;
this is not a published supported attachment contract. It does not expose a
complete raw event stream or prove that every running descendant has exited.
`DescendantCompletionQualified` is always false, including when native status
is `idle` or `notLoaded`. Production handoff cannot use this snapshot alone.

## Isolated relay qualification

`HarnessRelay.exe --core <absolute-core> [--snapshot <new-descriptor>] -- <args>`
is a separate development experiment. It forwards native stdin/stdout/stderr
bytes and exit status unchanged and observes lifecycle identities without
retaining prompt, command, output, or approval-decision payloads. Its local
snapshot endpoint is read-only and generation-bound. Lost/malformed/oversized
observations invalidate coverage without truncating the native stream. Closing
the snapshot service does not terminate the core. Model-turn completion does
not clear an outstanding command, and an approval reply alone does not clear a
pending native approval request.

The real pinned core completed `initialize` and `thread/loaded/list` through the
relay in a fresh diagnostic home, with matching snapshot generation and no
observation loss. No model turn or command ran in that qualification. All relay
snapshots/descriptors explicitly remain qualification-only. The launcher and
account settings do not select this relay; the portable package excludes it.
In particular, it is not installed as `CODEX_CLI_PATH`: the inspected Windows
host removes native registration/package flags for generic CLI overrides.
Preserving byte flow in isolation does not qualify that Desktop bootstrap.

## Desktop bootstrap adapter qualification

Read-only inspection of the current running beta root, its app-server host
and actual core found all three unpackaged. Neither
`CODEX_WINDOWS_REGISTERED_CORE` nor `CODEX_WINDOWS_SANDBOX_PACKAGE_FAMILY`
was present in the core environment. The actual native command line likewise
had no registered-service feature override. Therefore the registered-package
concern above is not a measured loss for this particular running configuration.
It remains a separate unqualified configuration; the adapter rejects it.

A selected inert read from the currently installed ASAR found another material
override difference: Desktop supplies its MCP launch-directory arguments only
for the bundled selection. Its current app-server-host member hash is
`4cb4e144ad1e5030846fba5eaa3794fb96c73b3ec5127ca92ac2867aa1e9725a`.
This is ordinary source-text inspection, not a new complete REA graph, and
does not replace the earlier selected-source analysis or its stated limits.

`DesktopRelayBootstrap` is a development adapter for that observed unpackaged
path. It requires the exact recorded frontend arguments and core hash; its only
allowed omitted arguments are complete MCP launch-directory tuples. It restores
recorded native Git bootstrap additions while preserving inherited entries,
keeps the current account/IPC environment, and replaces only the selected
executable directory appended to PATH. It never restores a live core's full PATH snapshot:
that process has already added temporary arg0/runtime directories. It rejects
changed policy arguments, core bytes, incomplete inherited configuration, unqualified
registered-package flags, account-home replacement and option injection.

The development relay opts in only with an exact-hash reference and fresh
research snapshot, and restricts this mode to the existing dedicated beta
home. It is not selected by default or included in the portable package.
`tools/qualify_desktop_relay.py` captures only the bootstrap fields from the
verified current beta source, then tests an owned private core connection with
`initialize` and `thread/loaded/list`. It never starts/resumes a thread or sends
a model/tool/approval request. Forty-six relay checks passed. The pinned real
core initialized, exposed a generation-bound observation with no lost events,
returned an empty private loaded-thread list and exited normally with code 0.
The real Desktop/core PID and creation identities stayed unchanged.

This proves private initialization and observation through the adapter. It does
not prove that Desktop propagates the candidate environment/arguments, retains
native sandbox/approval behavior, or supplies complete descendant/provider
activity. No current source, legacy marker or command barrier was promoted or
cleared on the strength of this qualification.

## Explicit beta startup selection

The guarded launcher now understands an explicit private next-launch selector
for the dedicated beta fixture. It verifies immutable helper/reference hashes,
the profile and runtime, native-core bytes and all MCP launch directories before
creating Desktop. An already-open source continues with its captured launch
identity. Removing/changing the next-launch selector does not alter it.

The startup journal advances to schema 2 only when a relay source is created.
That source retains the exact component/reference hashes and a unique snapshot
location; older readers reject schema 2 rather than silently dropping the
extension. Recovery verifies the saved source's artifacts. Changed relay bytes
invalidate and persist the source without clearing ownership or activity.
The ordinary full-profile kernel fence remains in force. A qualification-only
relay observation cannot provide handoff permission or erase old barriers.

Auxiliary native CLI calls, including login/status/version and credentials, are
forwarded without MCP additions or lifecycle parsing. App-server arguments
still require an exact match. Native Git bootstrap entries are appended to the
current inherited entries, preserving changes made since the reference was
captured. The common node bootstrap value uses the native host's resolved path,
not the parent's earlier bundled value. Current inert host inspection confirms
that the executable directory is appended to PATH, retaining existing search
order and avoiding duplicate native-core entries.

Fifteen added launch/recovery checks cover selection isolation, source identity,
schema separation, exact living-process recovery, artifact tampering and
preservation of unresolved work. The regression batch passed 605 checks and
the native process-group probe. Subsequent launch-environment corrections
passed 46 relay and 37 native startup/recovery checks; native private
initialization and auxiliary version forwarding both exited with code 0.
The two real Desktop roots and beta core remained unchanged. The local beta
selector is staged, but actual Desktop propagation and sandbox/approval/lifetime
acceptance still require a new beta process. No hook definitions or trust changed.

## First actual startup attempt and recovery

The first beta attempt with the selector enabled failed before the normal
window appeared. Desktop showed its organization-settings recovery dialog;
Dock timed out waiting for the normal window. No relay snapshot was created,
and the startup intent remained unbound. The selector was disabled and retained
as a diagnostic backup. After the user quit that failed process, normal native
startup reopened the secondary account. Both accounts reported ready, the
secondary's actual native core was present and its existing test chat remained
accessible. No sign-out, auth edit or hook/trust change was used for recovery.

The pinned startup code has separate `--print-startup-config` and
`--startup-oauth` control paths, with a different argument shape and protocol
from the normal app-server. The relay had incorrectly rejected these app-server
invocations. A private reproduction returned valid startup-policy output from
the official core with exit 0 and no output from the old relay with exit 1.
Thus the generic organization-settings message was not evidence of a network
or account failure in this attempt.

The adapter now recognizes only those exact native startup-control shapes and
Desktop's explicit startup-client schema. It forwards them without MCP additions,
lifecycle observation or replacement configuration; extra policy flags remain
rejected. The policy RPC is `configRequirements/read`, without the normal
initialize handshake. Fifty-two relay checks passed. The fixed candidate passed
both real read-only policy modes, auxiliary version forwarding and normal
private initialization, all with normal exit and no model/tool execution.
The actual windows remained on their normal native launch path. The selector
remains disabled; the fix has not yet been accepted in another Desktop launch.

The corrected candidate subsequently passed 55 relay checks and all four private
native checks (version, policy output, policy RPC and normal initialization).
Its snapshot now includes a bounded set of failure-category names for filtered
notifications, unmatched lifecycle records, invalid/oversized records or lost
snapshot service. It retains no failing message text or tool output, and a
failure still changes observation confidence only, never native stream bytes.

The corrected immutable files and a separate inactive candidate are staged.
The launch-preview tool verifies that candidate without making it the active
next-launch selection or starting a process. Current beta inspection also found
a provider-owned secondary app-server below the same Desktop root. Qualification
therefore selects the primary Desktop launch shape explicitly; success from its
stream does not prove complete provider/descendant coverage.

## Desktop observer coverage correction

After the user fully quit the secondary, the policy-corrected relay opened its
normal Desktop window successfully. A single inspector in the existing beta
test chat completed with exit 0 and AppContainer=1, without an enrollment wrapper.
The primary account remained open. The existing PowerShell provider warning
persisted. This verifies that one sandboxed command, not complete native
approval, provider, descendant or handoff coverage.

The observer lost confidence on Desktop's notification exclusions and a record
larger than its old four-MiB limit. It must not recover confidence by forgetting
those gaps. The replacement uses a streaming JSON metadata projection with a
256-KiB byte queue, bounded field/depth/name quotas and bounded backpressure.
Unknown payload subtrees are skipped without being retained or spooled. Native
bytes are still forwarded unchanged; an invalid record, excessive metadata or
observer timeout loses confidence. Completed requests are registered before
their terminating newline is forwarded, preserving immediate-response ordering.

The pinned Desktop suppresses legacy and informational notifications while
retaining modern turn/item start/completion and server-request resolution.
The observer now accepts those known exclusions. Required or unknown modern
exclusions still invalidate coverage; thread status and thread closure are
never substitutes for exact lifecycle completion.

Sixty-four relay checks pass, including eight-MiB response/history projection,
byte equality, lifecycle fields after large payloads, independent tool/approval
barriers after model completion, initialization errors and bounded fields.
Private native qualification passed version, both policy modes, initialization
with the actual 75 exclusions, and a read-only existing-chat history request
(134,926 bytes). Its snapshot retained thread metadata with no lost observation
or pending client requests. Both actual Desktop/core identities stayed unchanged;
no model or tool was started in that private qualification.

After another user-controlled full Quit, the immutable replacement opened the
secondary successfully. Its actual stream initialized without observation loss.
The authorized existing-chat inspector completed in AppContainer=1 with exit 0;
snapshots captured its model turn, running command, then their exact completion.
Both windows remained responsive. A subsequent native approval request was
captured with its turn, command and pending server request still active. After
the user clicked the visible Allow once button, it completed outside the
sandbox with exit 0 and AppContainer=0. Approval, command and model markers in
the observer all cleared without loss. This is actual primary-stream evidence,
not qualification of every provider or descendant path.

Earlier lost streams remain lost. No snapshot here authorizes handoff or erases
existing unknown barriers. The portable preview excludes this experimental relay.

## Logical harness proof required for handoff

`NativeOwnershipRuntime.VerifyIdle` now requires a separate qualified harness
proof in addition to the ledger barriers and a fresh kernel-empty result. A
missing proof raises an explicit ownership-preserving error. The production
startup path supplies no such proof yet: its qualification-only relay and hook
markers cannot establish complete model/provider activity or close every
admission path. In particular, delegated starts can bypass prompt hooks.

Controlled broker tests supply an explicit fixture oracle. They prove that
completed command history, empty ledger markers and native quiescence still
cannot transfer ownership while that oracle is unavailable; the owner and
pending target remain intact. Those tests are not production harness evidence. The full regression batch
passed 628 checks plus the native process-group probe.
This safety correction is built separately and is not yet installed in the
running Dock. Installing it must preserve the older native group references
still held by that process. Complete live handoff remains unfinished.

## Persistent admission before native turn start

The next relay integration needs an ownership barrier before forwarding any
request that can start managed model work. Waiting for `turn/started` leaves a
gap in which handoff could finish after the request was accepted. The new
coordinator API reserves that barrier first, using a unique request nonce,
thread, physical checkout and exact native startup generation/process identity.
It stores neither input text nor an execution or approval decision.

Ledger schema 5 preserves the reservation across coordinator restart. Readers
which understand only schema 4 reject the new ledger. Existing ownership,
uncertainty, pending transfers, commands and native completion records migrate
without being discarded. A reservation has its own typed marker; a session-end
hint or turn-history lookup cannot clear it. A native start binds that marker
to the exact thread/turn atomically, including when handoff became pending
after admission. No intermediate state appears idle. Failed source checks,
changed request identities and unknown outcomes retain the owner and barrier.

Twenty-seven focused checks cover restart, migration, competing account claims,
receipt mutation/replay, pending handoff, source loss, exact turn binding and
typed metadata reconciliation. The full regression batch passed 655 checks
plus the native process-group probe. A repeated receipt is not permission to replay
execution. An unresolved same-chat start cannot be replaced with another one.
The 8,192-record history bound refuses further admissions until history is
reconciled; no timeout expires a reservation.

The broker now exposes metadata-only `harness-reserve` and `harness-bind`
operations. It pins the connected caller's kernel creation identity, requires
membership in the exact account group and a separate qualified peer policy,
and rechecks the captured startup source inside the ownership transaction.
Native-job membership by itself is insufficient. New admissions refresh the
effective hook guard before the transaction. A binding receipt from another
account or startup generation is rejected without removing its barrier.

Thirty-seven controlled native broker/fence checks pass, including the new
authenticated reservation/binding path and rejection of an outside process.
The full batch passed 662 checks plus the native process-group probe. The
27-check admission batch also passed with an actual legacy JSON layout that
omits the new field. Separately, the currently installed schema-4 executable
rejected a controlled schema-5 ledger without modifying its pending reservation
or starting an account.
The production startup path has no qualified peer policy yet, so it refuses
these operations. That policy must verify the exact relay PID/birth and
immutable component identity; controlled fixture policies are not a substitute.

This API is not wired into the live relay or installed Dock. Remaining work is
to buffer and classify complete frontend requests before forwarding, qualify
the production peer policy, correlate native replies/events, cover queue/resume
and provider paths, and qualify the complete admission/lifetime proof. The
existing qualification-only relay remains byte-preserving and read-only.

## Frontend admission transport under qualification

`HarnessFrontendGate` now provides an explicitly injected transport path for
the reservation API. It holds a complete frontend record before deciding
whether to forward it; sending a prefix before admission would make safe
rejection impossible. Records are bounded at 64 MiB by default, held in memory
without disk spooling, and cleared after the write finishes. The parser projects
identity/workspace metadata without materializing prompt or other payload text.
It separately validates all UTF-8 bytes, including skipped strings.

Known work routes require initialized, loss-free observation, an existing chat
identity, a known absolute workspace and a matching pending receipt. Coverage
is checked again after reservation and request correlation. A denied start is
not forwarded; it receives a correlated local RPC error. Broker errors/timeouts
never erase a reservation, resend execution or close native input. Approval
responses and explicitly classified control/read-only routes bypass the
coordinator and retain their bytes. Unclassified methods are rejected before
forwarding, including execution and queued-start routes not yet implemented.
Malformed/oversized records lose confidence and are drained without forwarding
a prefix or preventing the following control response from being processed.

`HarnessOutputMux` streams native output while holding a record lock through
its newline. Local errors therefore appear only between complete native
records, including when a native record is split inside a UTF-8 character.
Native EOF releases waiting writers with an error; a synthetic response cannot
be appended to an incomplete native record. An optional injected gate in
`HarnessRelay.Run` uses this writer and the same activity observer. The existing
CLI/Desktop candidate supplies no gate and retains its prior passive path.

Thirty-five focused checks cover framing, large records, source loss during
reservation, receipt identity, coordinator failure, following approval/control
traffic, native output serialization and an actual echo subprocess. In that
subprocess test, a denied start never reached the backend, its following
approval reply reached it unchanged, and native stderr/exit code were preserved.
That is transport evidence, not a native model/approval execution qualification.
The full batch passed 694 checks plus the native process-group probe before
the final route hardening; the subsequent 35-check focused batch passed.

The gate is not enabled for either account. New-chat identity creation is
available only with the explicit creation callback described below; queue/resume outcomes, full work-route
classification, source qualification and native response/event binding still
need implementation/qualification before activation. A record above the size
limit has no trusted correlation ID and gets an uncorrelated parse/size error;
its Desktop UX also remains unqualified. Complete live handoff is unfinished.

## Native model reply/event correlation

`HarnessTurnBinder` now connects an injected gate's `turn/start` reservation to
its native reply and lifecycle events. It records the forwarding checkpoint
before the first native byte is sent, then requires the exact turn ID from the
correlated response and a matching native `turn/started` event. Neither a reply
alone nor a same-thread event guesses that identity. Start/completion can arrive
before or after the reply without creating an idle gap. A start without an
admitted forwarding checkpoint invalidates coverage.

The projection callback performs bounded metadata bookkeeping only. A separate
worker commits the binding and terminal model marker through authenticated
broker operations. A blocked broker does not block the native reader. Lost
acknowledgments retry those idempotent metadata operations, never the execution
request; the five-second retry delay never expires activity. Source changes,
missing evidence, native RPC errors and unknown outcomes retain their barriers.
Another successful model cannot hide a request's unresolved diagnostic.

The new `harness-model-complete` operation accepts only a matching bound
admission from the current qualified peer/source. It removes that model marker
alone; commands, approvals, children, uncertainty and native process proof stay
independent. Replaying a completed model observation does not reclaim ownership
or resurrect a model. The same source/peer creation checks used for admission
apply to this operation.

Seventeen focused correlation checks pass, including both reply/event orders,
completion before reply, blocked metadata writes, lost acknowledgments, exact
turn matching, changed source, persistent unknown outcomes and an unforwarded
reservation. Forty-one native broker/fence checks pass, including terminal-model
IPC identity and preservation of the other turn, command and approval markers.
The full regression batch passed 718 checks plus the native process-group probe.
These are controlled integration checks; the live secondary still uses its
older passive observer. Its native approval round trip subsequently passed.

Binder snapshots remain qualification-only. This component handles `turn/start`
and the explicit provisional `thread/start` and active-turn paths below; queue/resume semantics, complete workspace/environment coverage,
autonomous child/provider routes, production peer qualification and complete
tool/session/descendant coverage remain to be implemented/qualified. The CLI
candidate does not construct this gate/binder, and neither account was restarted
or promoted to complete handoff protection by these tests.

## Effective workspace admission

The newer prototype tracks effective workspaces separately from saved thread
metadata. The pinned protocol's `TurnStartParams.cwd` applies to the current
and subsequent turns; `ThreadSettingsUpdateParams.cwd` changes future turns.
Start/resume/fork responses supply a top-level effective `cwd`, while
`thread/settings/updated` carries it under `params.threadSettings.cwd`.
The `cwd` inside a thread-history object can describe the initial folder and
must not replace confirmed current settings.

`HarnessWorkspaceTracker` correlates workspace-changing requests with native
responses. A pending change blocks work that would inherit that future folder, and settings
notifications do not erase unresolved RPCs. Successful override acknowledgment
updates subsequent admissions. Newer effective-settings notifications take
precedence over a delayed response's path spelling. Overlapping changes and
failed outcomes remain uncertain until a fresh settings observation resolves
them; neither an old folder nor a stale fallback repairs that uncertainty.
Snapshot fields distinguish known and pending workspace state.

Admission captures the workspace revision before calling the coordinator.
The gate rechecks it under the activity observer lock before correlating the
request for forwarding. A change during admission denies forwarding while
preserving the durable reservation. A callback that resolves current settings
also runs outside observer locks and cannot overwrite a concurrent change.
The binder defaults to requiring observed native settings; a caller supplying
a fallback is responsible for a qualified current-settings source. Saved
history alone is insufficient. Root-relative and drive-relative paths are
rejected before reservation; physical aliases and checkout ownership are
resolved by the coordinator as before.

Alternate resume `path`, injected `history`, and `config` sources are projected
as presence only, never copied. This prototype rejects them before admission
because they can change the actual chat or effective settings. Their native
support still needs implementation, along with queue
binding, additional runtime workspace roots, environment selection and full
provider coverage. This is not a reduced-feature completion claim.

Thirty-two focused checks pass. They include an actual ownership conflict in
the effective folder while both saved history and the fallback point to an
unowned old folder, pending/failed changes, sticky turn overrides, either
ordering of overlapping replies, delayed resume responses, changes during
resolver/coordinator calls, and an eight-MiB injected history retained only as
presence. Existing relay/transport/model-binding checks also pass. These are
controlled protocol tests, not actual Desktop qualification. The installed
relay remains the older passive observer; no account or trusted helper was
restarted or replaced by this change.

## Provisional new-chat admission

An explicitly configured binder can now handle ordinary `thread/start` before
a native chat ID exists. The gate requires an explicit absolute workspace,
reserves its physical checkout through the authenticated broker, and forwards
the original startup bytes only after that durable checkpoint. It does not
invent a native chat/turn ID, rewrite instructions, or issue any approval.
Without the creation callback this route remains disabled. Configuration
overrides and the broader environment/workspace variants remain unqualified.

Ledger schema 6 adds a `thread/start` admission kind with a nullable request
thread and a separate `CreatedThreadId`. The provisional barrier survives
coordinator restart and blocks handoff. A matching native reply and matching
`thread/started` event must both identify the created chat, in either order.
The broker verifies the current authenticated source and resolves the reply's
effective folder to the same reserved physical checkout before atomically
recording the native ID and removing only that startup barrier. A subsequent
model turn uses ordinary, separate admission for the actual new chat.

Creation metadata cannot bind or complete a model. Confirmation is idempotent;
replaying it after a handoff cannot reclaim ownership. Lost acknowledgments
retry metadata only, never native startup. Errors, source changes, checkout
mismatches, and unexpected model work retain barriers or lose coverage rather
than infer success. History reconciliation treats only pending creation records
as provisional; it never queries a fabricated model identity. Migration from
schema 5 preserves its existing pending model admissions, and readers through
schema 5 reject schema 6 instead of dropping the new barriers.

Controlled protocol tests cover new-chat creation followed by its first turn,
both reply/event orders, startup pending during handoff, coordinator recovery,
lost acknowledgments, replay after transfer, unknown outcomes and unexpected
unadmitted model work. Native process/IPC fixtures additionally exercise the
exact peer/source checks, rejection of a different generation or checkout, and
preservation of an independent running model and command. These are controlled
fixtures, not actual Desktop new-chat qualification. The CLI candidate still
does not construct the gate/binder, and neither running account was restarted.

## Active-turn input and workspace scope

The prototype now admits `turn/steer` against an exact, previously admitted
active turn. The pinned protocol requires `expectedTurnId`; its reply names
the affected `turnId`. The binder requires an observed active model with a
committed admission and retains its original workspace/physical checkout.
It does not infer that workspace from a chat's current settings: native
settings can already select a different folder for future turns while the
running model still uses its original folder.

Each new input receives a separate durable pre-forward reservation. The broker
checks its expected physical checkout before claiming anything; changing that
identity rejects admission without a partial lease. A pending handoff in the
active checkout blocks new input even if future settings point elsewhere.
The native bytes and `expectedTurnId` are preserved. A matching reply can bind
to the already-observed model without waiting for another turn-start event.
Model completion before that reply leaves the new provisional barrier active;
its later reply/binding/completion cannot create an idle gap. Commands and
children remain independent barriers.

The older `turn/start` route can also add input to a running model. This
prototype supports that path only when its confirmed future folder equals
the admitted active folder and it has no workspace override. Unlike explicit
steering, it has no native active-turn precondition: if the model finishes
first, it could start a new turn. Divergent folders, workspace overrides, or
unconfirmed future settings therefore remain rejected on that route pending
complete scope qualification. An unexpected steering reply or unknown native
outcome preserves barriers or loses coverage; no execution is retried.

Twenty-six focused checks cover both input routes and reply/completion orders,
the different active/future folder case with an independently owned future
checkout, pending handoff, stale expected turns, wrong replies, native errors,
privacy and preservation of running tools/children. Fifty native broker/fence
checks include rejection of an incorrect physical-checkout precondition with
no ownership/admission mutation. These are controlled fixtures; actual Desktop
steering, queue/resume behavior, full workspace/provider coverage and complete
live handoff still need qualification. The installed passive relay and both
account roots remain separate from this development build.

## Persistent provider metadata and write-root investigation

### Native startup metadata, 15 December 2026

The passive harness observer now records `mcpServer/startupStatus/updated`
events by exact server name, chat and environment. It preserves starting,
ready, failed and cancelled states, distinguishes duplicate starting events
from a later startup attempt, bounds retained entries, and stores neither
error bodies nor authentication data. Scalar provider status and the existing
object-valued chat status both survive the bounded streaming projection.
Frontend messages cannot supply this native observation. Suppressed startup
notifications or malformed metadata lose observation coverage.

The qualification gate permits the native `mcpServerStatus/list` request
unchanged and tracks it as pending until its matching response. This supports
catalog discovery without inventing model/work admission. It does not admit
provider refresh or other unqualified methods. A catalog lookup can initialize
a server; it is not a process-state-free operation.

`tools/probe_provider_startup.py` exercised the installed core with SHA-256
`1b282960b16ec4295ca060ea1dd3f7db6825f6d4c5f030c8e63fb78ab717c418`.
It uses an isolated disposable home, an allowlist of OS environment variables,
and a fixture exposing no execution tools. The global lookup initialized the
fixture and fetched its empty catalog once, but returned `runtimeStatus: null`
without startup events. A separate per-chat test created only an ephemeral
fixture chat in that signed-out home, received matching starting/ready events,
and returned `runtimeStatus: connected`. Its fixture also initialized and listed
tools once. Both reported zero tool calls; neither sent a model turn, used
account credentials, changed real profile configuration or restarted Desktop.

These observations establish a per-chat startup signal, not complete provider
inventory, local process attribution, provider background-job completion, or
checkout idleness. No process has been exempted from the kernel fence. The
normal installed connection is unchanged; the updated passive qualification
observer still needs live connection qualification before its observations can
participate in an infrastructure seal. All 876 regression checks and the
native process-group probe passed; the focused relay/provider and frontend
framing batches passed 79 and 30 checks respectively.

A follow-up `--two-chats --full-inventory` probe checks the effective disposable
configuration contains exactly the owned fixture before catalog discovery. It
keeps per-process counters instead of overwriting one server's results with
another's. Both ephemeral chats returned the fixture as connected, with no
next page and matching starting/ready events. Four distinct fixture processes
were observed across this run; each initialized and listed once, with zero
tool calls. An earlier server-name-filtered two-chat run observed two fixture
processes. These are aggregate observations, not a mapping of native worker
lifetimes to chats. In particular, catalog entry count does not establish
process count, and one account-startup seal cannot cover every later chat's
provider startup. Both signed-in Desktop instances were left running.

Fresh read-only observations identify the remaining late host as Node running
creative-production 0.1.25's `mcp/server.bundle.mjs`, parented by the verified
beta core. The script's SHA-256 is
`a03956911837fe7f1a353f6b9870f1822d7e8f924bb01a98e4e029889ad0a161`;
the Node image's digest is
`d702daa815eabbff763c7d3808e235cf031cf2ca70211b56847bc72f51e240e5`.
Its actual environment has neither `CODEX_HOME` nor
`CREATIVE_PRODUCTION_HOME`, and neither injection variable is present. The
provider's root-selection function therefore selects
`%USERPROFILE%/.codex/creative-production`, rather than the isolated beta home.
The observed directory does not exist and is disjoint from the dedicated
beta checkout. This says nothing about an ancestor checkout containing it.
Node 24's [home-directory contract](https://nodejs.org/download/release/v24.22.1/docs/api/os.html#oshomedir)
uses `USERPROFILE` on Windows when it is defined.

Focused inert source reads locate the store class, action dispatch, root
selection, board locks, image import, preview generation and trace writes.
The reviewed application writes target its state root: server and board
traces, board JSON with atomic temporary files, lock directories and imported
assets/previews. Image input paths are resolved/read, then copied into that
store. This is a provider-specific candidate contract, not a generic Node or
MCP exemption. The earlier bundled analysis timed out with partial REA evidence;
its focused shell reads are ordinary source inspection, not complete REA
Evidence. Source positions and that review's explicit limits are retained in
`artifacts/provider-metadata/source-review.json`.

### Completed offline provider audit, 15 December 2026

A later offline REA 6.8.0 analysis completed for the same script digest without
executing the provider. The retained parent Evidence is
`ev_5b320ae45850d05ac73e049c8f2937414eb2b1462826289b32a3999d713f57a9`,
saved outside the repository at
`%LOCALAPPDATA%/CodexDock/research/provider-rea-20261215.json`. Two independent
source reviews used that retained bundle rather than repeating the analysis.
Completion of the analysis does not mean complete semantic coverage: per-file
node and unknown ceilings were reached, the selected source's parse status is
partial, and the inventoried vendor file was not selected.

The inspected tool registration/action path supports these narrower findings
(positions are zero-based UTF-8 bytes in the digest-pinned script):

- `v5e` at 2157194 takes `CREATIVE_PRODUCTION_HOME` verbatim, otherwise deriving
  a state root from `CODEX_HOME` or the user's home. This function neither
  canonicalizes the root nor requires an absolute path. A relative override
  could therefore put state beneath a working directory.
- `Une` at 2175275 awaits tracing, the dispatched action, completion tracing,
  and trace reading before returning success. Image import at 2155690 and
  board writes at 2156990 await their local mutation chains. A successful call
  completes its own inspected work; another admitted call can still be active.
- `beginGeneration` at 2151092 writes a workflow placeholder; it does not start
  a generation job. `complete_generation` reads an existing absolute image
  source and imports it into the state root. A generating placeholder is not
  evidence of either running work or quiescence.
- The widget timeout at 2165198 races a promise without cancelling the
  underlying operation. SDK cancellation/close aborts a context signal, but
  this provider callback does not consume it. A timeout, cancellation, or
  disconnected transport therefore cannot prove local writes have finished.
- The inspected action registration at 2173684 exposes no global busy/drain
  interface. Internal queues and board locks are not a completion API. Even
  the read action writes traces, and absence of a board lock cannot prove idle.

This static audit establishes neither universal filesystem confinement nor
runtime idleness. Loaded-module identity, reparse aliases, concurrent calls,
unselected code and other providers remain outside its proof. An absolute,
Dock-owned provider state root would improve account isolation, but would
still need native launch propagation and namespace validation. The current
handoff policy is unchanged: no persistent provider is exempted, and unknown
completion preserves checkout ownership.

`ProviderProcessMetadata` supplies a bounded .NET reader for the live settings
needed by that candidate. It pins one process handle and creation identity,
checks the exact executable digest and script-only command shape, and samples
the current directory and selected environment twice. Exit, identity mismatch,
unknown layout or changing samples fail closed. It reads no more than 256 KiB
of environment memory, decoding only the three selected root/home values. `NODE_OPTIONS`
and `NODE_PATH` return presence indicators; their values and unrelated values
are not returned. Temporary raw buffers are cleared. The reader has query and
VM-read access only; no target memory, environment, handles or execution state
are changed.

This process-parameter layout is qualified only for native x64 Windows
10.0.26300, the inspected host build. Microsoft documents that the
[PEB](https://learn.microsoft.com/en-us/windows/win32/api/winternl/ns-winternl-peb)
and [process parameters](https://learn.microsoft.com/en-us/windows/win32/api/winternl/ns-winternl-rtl_user_process_parameters)
may change; unsupported builds/architectures remain unknown rather than using
guessed offsets. Eleven native fixture checks cover Unicode/equals signs,
secret omission, presence-only fields, live changes, wrong process birth,
wrong image/script and exited processes. A separate .NET probe read the actual
host and agreed with the independent Python observation without changing it.

Metadata alone supplies no idle/write-confinement proof. Loaded script bytes
were not pinned before this existing host started. A production qualification
still needs launch-time module identity, physical namespace checks including
reparse/hardlink escapes, a current source-bound contract, and full independent
harness/provider coverage. No process has been excluded from the kernel fence,
no admission/handoff policy was enabled, and no account restart was requested.

The subsequent [restricted provider launch fixtures](provider-write-fence.md)
verified a pinned low-integrity Node provider and native MCP startup in two
disposable chats. A hard-link counterexample also demonstrates the limit of
directory-only write-confinement claims. No process exemption is enabled;
the managed-workflow boundary and missing production bindings remain explicit.

## Read-only inspection of the native command job

`NativeJobInspector` is a development-only self-inspector. It queries the
calling process's immediate job using a null job handle, reads token sandbox
state and prints bounded metadata. It never creates or assigns a job, copies
or retains a job handle, changes a limit or terminates a process. Microsoft's
[job query documentation](https://learn.microsoft.com/en-us/windows/win32/api/jobapi2/nf-jobapi2-queryinformationjobobject)
specifies that a null handle selects the immediate job in a nested hierarchy.
The flag meanings come from the
[basic limit structure](https://learn.microsoft.com/en-us/windows/win32/api/winnt/ns-winnt-jobobject_basic_limit_information).

A single authorized existing-beta-chat inspection completed with exit 0 in
AppContainer 1. Its immediate job reported flags `0x2000`: kill-on-close was
set, and both breakaway flags were unset. Its membership snapshot contained
three processes, including the inspector. The verified profile job is larger;
its later-started persistent creative-production MCP host and console were
absent from this immediate command-job snapshot. The shell's pre-existing
FileSystem provider initialization diagnostic persisted.

After the native model and command completed, the passive relay had no active
turns, items, server requests or pending client requests and no observation
loss. Fresh profile-wide kernel observation still reported the same MCP host
and console as work. This demonstrates separate native command and persistent
host lifetimes; it does not authorize filtering arbitrary Node processes or
clearing the retained ownership markers.

The development controller's additional action is fixed to this read-only
inspector in the dedicated beta workspace and requires its exact SHA-256
before sending. The usual profile/source/peer/idle-chat preflight still applies,
and the send remains single-shot. Evidence is in
`artifacts/native-job-inspection`, including the command result, inspector
hash, terminal relay snapshot and fresh raw kernel observation. No account was
restarted; authentication, trusted hooks/helpers and production handoff policy
were unchanged.

Completion qualification remains open: the snapshot alone supplies no durable
job identity, ownership of the native job handle or proof of its eventual
closure. Retaining a kill-on-close job would alter native lifetime behavior
and is not an acceptable shortcut. The actual outside-sandbox command path
and provider/descendant coverage also remain separate requirements. A local
control under this implementation chat's unsandboxed command harness reported
`0x2800` with breakaway enabled, so the sandbox result cannot be generalized to
all native execution modes.

A subsequent bounded beta test checked native descendant cleanup after parent
exit. Its fixture started a child with redirected standard streams and then
waited for an outside release. Both parent and child reported AppContainer 1,
flags `0x2000`, both breakaway flags unset, and the same five-PID membership
snapshot. The outside observer opened query/synchronization process handles
and verified both exact PID/creation identities before releasing the parent.
It never acquired a native job handle or issued a termination request.

The parent exited normally with code 0 while the child remained alive. Within
the following three-second observation window, the child exited with
`0xFFFFFFFF`, before a child release was sent, and without its normal-completion
marker. That is consistent with the harness's native job cleanup; this test
does not identify whether the core closed its final job handle or used another
native termination path. The command and model subsequently completed with
exit 0, and the relay cleared all activity without observation loss. The model
reported that no running session ID was returned, so this is not another
yielded-session qualification. The existing FileSystem initialization warning
persisted. Profile-wide kernel state still retained only the same persistent
MCP host and console.

Evidence is in `artifacts/native-job-lifetime`: both self-inspections, pinned
process observations, parent/child exit codes, exact native command/model
metadata, terminal relay state and raw profile kernel state. The fixture's
unique marker/release files stay in the dedicated beta workspace. This
establishes one actual sandboxed cleanup scenario, not a durable production
completion contract or generic provider coverage. Outside-sandbox execution,
native job identity/recovery and the independent persistent-host problem
remain unqualified. Authentication, hooks, immutable installed helpers and
both account startup identities were preserved.

## Actual relay approval and yielded-command completion

The user supplied a screenshot of the exact pending approval card and clicked
its visible Allow once button. The existing beta command completed with exit 0,
AppContainer=0 and the unique test marker. The observer saw its native request,
command and model all resolve with no lost observation. No approval was sent
programmatically and no reusable prefix rule was requested.

A fresh bounded lifetime fixture then ran in the same existing beta chat using
its normal sandbox. Both its parent and child reported AppContainer=1. The model
completed and reported native session 27250 without polling it, while the relay
retained the in-progress command item. A fresh kernel observation matched both
exact PID/creation identities in the verified profile job. The outside observer
created only that fixture's unique release file. Both processes exited; native
item completion arrived without a session poll. A read-only native history read
confirmed command exit 0 and `DOCK_LIFETIME_FINISHED`. The relay remained
initialized, loss-free and empty of model/item/server/client requests.

The profile-wide kernel fence still reports two live members started after the
original infrastructure seal: the `creative-production` 0.1.25 MCP Node host
and its console host. Its script is under the isolated beta plugin cache, and
the native core is its parent. This identifies the remaining blocker; it does
not prove that a persistent provider has no background work. Those processes
were not excluded, terminated or treated as an empty execution scope. The
installed ledger still retains the yielded command until its conservative
native completion proof succeeds, as well as the older unresolved activity.
Provider-aware completion and historical source recovery remain unfinished.

## Native lifetime startup qualification

`JobProcess` can assign a direct launch to a passive process group during
`CreateProcessW` using `PROC_THREAD_ATTRIBUTE_JOB_LIST`. The attribute list and
job handle remain valid through the call; success is checked against the exact
returned process creation time and actual job membership. It supplies the
normal executable, arguments, working directory, and environment without a CLI
override, parent-process override, inherited handles, shell wrapper, approval
decision, quotas, priorities, or kill-on-close setting. This is creation-time
assignment, not a claim that a launcher crash during an unreturned Windows API
call is an all-or-nothing transaction. Missing verification remains unknown.

Seventeen real-process checks verify initial membership, immediate descendant
inheritance, survival of the initial process exiting, survival of the observer
handle closing, normal eventual completion, and exact Unicode arguments,
environment and working directory. Recovery checks compare the saved retained
handle with the named native job object, reject a stale holder creation time or
another job object, and preserve the other reference on rejection. Closing and
reopening the observer still verifies the exact retained object and surviving
descendant. Rejected launch options have no fallback.

`NativeAccountLifetime.exe --launch <profile-id>` prepares a dedicated cold-start
qualification using the normal Desktop launch settings and the same two-account
capacity/launch mutex. It refuses to quit, replace, or relaunch an already-open
account. A successful new window must belong to the created group; a passive
recovery handle is retained in the exact account main process, and a new private
descriptor is written under the local research directory. `--inspect <absolute
descriptor-path>` reopens that group and checks the account's main PID, creation
time, profile match, membership, and the retained handle's native object identity
without launching or terminating anything.
The normal launcher does not use this experiment, and the portable preview
package excludes the qualification executable.

The initial already-open beta account was safely refused. After the user's
explicit beta Quit, a real cold start on the earlier `26.1201.5006.0` Desktop
baseline succeeded. The sandbox inspector reported AppContainer=1, and an
unpolled sandbox command plus its child remained visible to independent native
job observers after the model turn ended. Both exited normally after their
controlled release. Native activity also reported `waitingOnApproval` before
the user clicked Approve; the approved command then reported AppContainer=0.
These observations preserve native sandbox/approval behavior without a command
wrapper. They do not qualify production handoff on the newer Desktop build.

That launch remains qualification-only: its hooks logged events but did not
close managed admission before startup. Its later process inventory cannot be
promoted into a production infrastructure baseline. The Windows update on
11 December was checked separately for profile launch and restore, as recorded
in [validation](validation.md#desktop-update-on-11-december-2026).

## Native ownership integration

`NativeExecutionFence` now distinguishes guarded startup infrastructure from
later command/descendant processes. It accepts a receipt tied to the exact
creation-time launch and native job object; it rejects retroactive assignment,
a reused group, changed runtime identity, and lost admission-guard provenance.
Its infrastructure snapshot seals once before the first admitted managed tool.
Later observations cannot expand that snapshot around running work. Snapshots
pin process objects and recheck membership to reject unstable PID identities.

`NativeOwnershipRuntime` connects that proof to the normal broker. Hook clients
must match the IPC peer's PID/creation time and belong to the correct account
group. Before admitting a command, the runtime must save its sealed startup
source successfully. A failed/missing checkpoint writer blocks admission before
the coordinator records a tool or claims ownership. The admitted command stays
unchanged and returns no approval decision.

Ledger schema 4 records only the command's account, physical root, exact
session/turn/tool identity, native scope generation, runtime and main-process
identity, and completion state. Migration preserves earlier owners, pending
transfers and enrollment barriers. Native-mode Stop/Interrupt hints do not
alone clear model activity. An authenticated SessionEnd closes only that
session's model markers, including ephemeral sessions without saved metadata;
it cannot clear tools, approvals, children, uncertainty or native processes.
Typed terminal metadata can reconcile the
exact model turn; clearing an unpolled native command additionally needs a fresh
quiescent kernel fence with the same source identity and ledger revision.
Final handoff checks all remaining turns, tools, approvals, children,
uncertainty and native activity again inside the ownership transaction.

Actual guarded acceptance on 11 December exposed two liveness limits. An
ephemeral native session shut down without a saved turn record. Because its
SessionEnd had been ignored by the older broker, its model marker remains
unresolved; the new handler cannot reconstruct a previously discarded event.
Read-only native logs are diagnostic evidence, not a production completion
source. Missing saved metadata is now reported in the ownership view and
never supplies a release decision.

A persistent MCP Node server and its console helper also started after the
immutable infrastructure seal. The fence correctly retains them as later
processes, but this prevents kernel quiescence even after the bounded command
and child exit normally. Their names/command lines do not prove that they are
safe infrastructure or idle. No process allowlist, baseline expansion, timer
release or manual ledger clearing was added. A verified live native source
that distinguishes provider lifetime from command work is still required
before complete live handoff can be claimed. The existing read-thread adapter
and saved-history reader do not provide that proof.

The controlled broker integration puts the broker outside the account job,
matching deployment. It exercises checkpoint failure, an unchanged admitted
command, native approval bookkeeping, a living post-turn descendant, blocked
and successful transfers, stale/replaced completion sources and denial of the
former owner. At this earlier checkpoint, the production hook setup, guarded
launch/registration producer and complete two-account Desktop handoff
demonstration were unfinished. Hook setup/guarded startup have since been
implemented and partially exercised; complete live handoff remains unfinished.
See the current [progress checklist](progress.md).

The 11 December source checkpoint passed all 495 checks plus the native
process-group probe. The focused creation/fence/broker batch passed 64 checks.
Fixture metadata is published only after closing its writer, and fixtures wait
for startup readiness while execution admission remains closed before sealing.
Tests wait for fresh kernel evidence rather than assuming a child exit handle
alone proves the group's quiescence. These checks do not enable production
protection or replace the remaining actual Desktop acceptance work.

## Guarded startup and restart connection

`NativeProfileSessions` now supplies the launch/registration producer. It writes
a startup intent before creating a profile process, then saves the exact bound
root, native job reference, guard stamp and metadata-reader paths before
publishing its connection to the broker. Startup does not hold the binding lock
while waiting for Desktop: an early hook can fail closed immediately instead
of deadlocking against account startup. The launcher retains normal Desktop
launch settings and the existing two-account launch mutex/capacity checks.

The journal is `native-sessions.json` under Dock's existing data directory.
It retains prior generations rather than discarding unresolved activity when
an account starts again. Closing Dock closes observer handles; the account's
retained native reference preserves recovery without terminating any process.
A matching live profile can be recovered lazily from its saved PID, creation
time, runtime and guard identity. A profile opened without that record remains
unqualified; ordinary process discovery cannot manufacture its provenance.

The newer, uninstalled prototype also requires historical kernel coverage in
the final handoff check. Its observer table associates every retained native
job with its startup generation. A fresh account's empty work delta cannot
hide a descendant from an earlier account root, even after that command's
terminal hook has cleared its tool marker. Every earlier group must become
entirely empty, including infrastructure; no names or baseline exemptions are
used to disregard its remaining processes. The exact already-verified job
handle remains held while its empty result is saved as `KernelDrained` in
journal schema 3. That monotonic checkpoint survives Dock restart. Older
journal readers reject schema 3, and later launches preserve its version.
Retiring an exited root and gracefully closing Dock also checkpoint any
already-observed empty groups, so this evidence does not depend on first
requesting a handoff. A failed checkpoint leaves the historical state unknown.

A missing old observer without a saved drain checkpoint remains unknown.
Reopening an old job name after root exit cannot qualify it, because the name
could now refer to another object. Missing metadata, guard loss, and failed
startup records do not become empty-group proofs. Saving a drain checkpoint
does not clear model/tool markers or transfer ownership. Migration of existing
old generations without such proof still needs reconciliation; this change
does not qualify the installed accounts or enable live handoff.

Controlled native-process checks exercise a root exiting while its child
continues, a replacement root whose own group is idle, refusal of a real
ownership transaction, normal child completion, persistence/recovery of the
exact empty-group proof, and a subsequent controlled transfer. Logical harness
idle is supplied by the fixture. The tests also exposed a retained exited
process object still reporting its creation time; root liveness now checks
the exit time as well, and retained-handle recovery rejects exited holders.

Restart before the first tool is supported only through the journal's
write-before-admission protocol: its saved source must still be unsealed with
no native command activity for that generation. Recovery does not call it idle.
The first protected tool must seal and save infrastructure before admission.
Once sealed, the saved baseline cannot be replaced. Observed guard loss is
sticky and saved; restoring the previous definitions cannot erase the gap,
including after restarting Dock. Missing initialized journal data also refuses
replacement provenance while preserving checkout ownership.

The managed controller factory now connects this producer to the native broker
and routes account-row opens through guarded startup. Existing windows can be
shown without launching replacements. The normal entry point selects the
preview unless explicit managed setup has been installed. The supplied guard
verifier is a required dependency, not an inferred promise of trust. Controlled native-process tests cover this
producer's restart, child-lifetime and invalidation behavior; they do not prove
that the actual user accounts are enrolled in production protection.

## Handoff from a fully stopped account

The managed controller now has a separate whole-account shutdown path. A
source can be eligible for an explicit handoff after its processes exit,
without being eligible to start new work. The destination still needs its
ordinary live, guarded startup connection. The broker and ownership view
carry separate source-handoff and work-readiness errors for this distinction.

`NativeProfileSessions.VerifyStoppedAccount` requires startup history, exact
guard continuity, no matching open Desktop instance, no launch in progress,
and positive empty-group evidence for every recorded account generation.
It uses the retained verified observer or an existing schema-3 `KernelDrained`
checkpoint. Root exit, an empty process inventory, an empty reopened job name,
missing history, an incomplete launch, or a guard-observation gap cannot supply
this proof. New positive empty-group observations are saved durably while the
original handles remain held. A subsequent account generation makes the
shutdown check fail until that generation also drains.

Completion holds the same cross-process launch mutex used to open accounts,
through refreshed trust checks and the final ownership transaction. Acquisition
is nonblocking: a launch may need this serial broker for hooks, so completion
refuses a concurrent launch rather than waiting and deadlocking it. Both
accounts' effective trust is refreshed before the transaction. The transaction
still checks fresh source/destination readiness and shutdown evidence. Model,
tool, approval, child, unresolved command and uncertainty barriers are retained;
this path does not reconcile or delete them. No Quit, cancellation or process
termination is issued by handoff.

Twenty-two controlled native/broker checks cover a root exiting with a live
child, normal descendant completion, missing observers before and after that
exit, positive checkpoint/restart recovery, independent lifecycle barriers,
fresh trust failure, the launch mutex and a reopened source generation. Six
additional ownership-view checks cover source/destination readiness and
unknown shutdown evidence in both themes. These tests use disposable native
fixtures, not signed-in account restarts. Running-account harness/provider
completion still needs qualification and is not replaced by this extra path.

A read-only check of the installed personal profile found six recorded startup
generations, no saved drain checkpoints and one incomplete launch. Therefore
this implementation cannot declare that profile's old lifetimes finished or
unlock its existing checkout. Historical-data migration and actual Desktop
shutdown/handoff acceptance remain unfinished. No live registry, hooks,
components or account process was changed by these development checks.

The separate [Windows restart witness](restart-recovery.md) now supports
historical lifetime recovery without promoting a missing observer into an
original-job proof. Its actual restart qualification and independent logical
activity requirements remain explicit in that guide.

## Explicit hook setup and shortcut routing

`DockSetup.exe` prepares each account's ten definitions without editing its
live hook file. The candidate invokes a helper frozen under a SHA-256 component
directory and names the exact registry/profile. Installing preserves unrelated
settings and a unique backup, rejects a live file changed after preparation,
and records explicit managed mode. It never grants trust. Repeating an
unchanged installation does not replace the original backup. Removal is
deliberate and scoped to the exact owned definitions; account, ownership and
startup data remain intact.

`HookTrustReader` can initialize and call only `hooks/list` and `config/read`
over its private bounded metadata connection. It cannot trust, enable, execute,
resume or approve anything. `ManagedHookGuard` validates the effective workspace,
source file, exact command, handler type, matcher, synchronous mode, timeout,
status label, enabled flag and native trust state for all ten required events.
The pinned runtime reports hooks stable/enabled by default; an explicit false
feature override is rejected. Native trust is refreshed before managed prompt,
tool and approval admission and before both sides of a completed handoff.
Slow trust reads occur outside the ownership ledger transaction; the final
transaction still rechecks source identity, installed bytes, all activity
barriers and fresh kernel evidence. Known trust revocation invalidates the
source rather than falling back to an old successful observation.

The launcher now selects its native controller only after explicit setup. A
`--open` shortcut starts/connects to the companion's broker, verifies that it
advertises native tracking, and creates a guarded source using the same launch
mutex. The main broker lazily recovers that saved source. A preview broker is
rejected instead of being mistaken for guarded startup. Existing windows can
still be shown. An untracked window needs deliberate Quit/reopen before work
can be admitted. These paths preserve native execution and approval behavior;
the actual two-account workflow and broader acceptance remain to be verified.

The remaining handoff work is to qualify complete harness-state/descendant
completion source, including approval waits and interactive sessions, against
the required cross-account guarantees. Empty saved activity, a `notLoaded`
thread status, or a terminal model turn cannot substitute for that proof.
Production protection remains disabled until this is resolved. Specialized
tools that bypass hooks remain outside complete enforcement; the agreed
boundary is managed-workflow collision prevention.

## Experimental code

`CommandBroker.CreateEnrollmentFixture` explicitly selects the earlier shell
enrollment experiment. Only tests and the development probe use that factory.
The normal constructor and launcher cannot opt into it through a hook request.
Its source mapping, shell wrapper, native jobs, and helper remain available to
recover existing fixtures and retain the evidence already gathered; they are
not prerequisites for the normal ownership broker.

This split does not establish that custom native tracking is unnecessary for
every descendant-lifetime requirement. It prevents that experiment from
silently becoming the normal execution architecture while the harness
integration is assessed. No further user-driven enrollment probes are planned
as a prerequisite for implementing the normal ownership flow.
