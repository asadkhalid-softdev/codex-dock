# Persistent provider launch qualification

**Deferred with checkout coordination on 16 December 2026.** The normal
launcher does not select these experiments. This evidence is retained for
possible future work; it is not an active completion requirement. See
[progress](progress.md).

This is a development investigation, not enabled checkout protection. The
normal launcher, installed profiles, trusted hooks and Desktop bundle are
unchanged. No provider or descendant receives an infrastructure exemption.

The agreed product boundary remains accidental collisions in managed project
starts/resumes and explicit handoff after active work and tracked commands
stop. Complete filesystem isolation through every tool is outside that scope.
The restriction below is a possible way to classify known persistent provider
infrastructure without pretending that a connected server is idle. It is not
a replacement for frontend admission, activity tracking or ownership checks.

## Native fixtures on 15 December 2026

`ProviderFenceProbe.exe` creates a unique direct child of the system temporary
directory. It changes permissions and integrity labels only on objects owned
by that new fixture. It supplies no account credentials. Node and the provider
entry script must match these SHA-256 values:

| Object | SHA-256 |
| --- | --- |
| Node executable | `d702daa815eabbff763c7d3808e235cf031cf2ca70211b56847bc72f51e240e5` |
| Creative-production 0.1.25 entry script | `a03956911837fe7f1a353f6b9870f1822d7e8f924bb01a98e4e029889ad0a161` |
| Native core used for startup qualification | `1b282960b16ec4295ca060ea1dd3f7db6825f6d4c5f030c8e63fb78ab717c418` |

The fixture creates a WRITE_RESTRICTED token with one new private restricting
SID, removes every privilege except SeChangeNotify, and lowers integrity to
4096. Only the owned state directory grants that SID write access. The source
process remains at medium integrity (8192). An operation under the actual
impersonated restricted thread token was denied permission to change an
outside fixture file's ACL, including when that file was already low integrity.

The Node parent and a detached Node child each retained the expected primary
token. Both could write state and read the outside fixture, but attempts to
modify its sentinel files or create new outside files failed. After the
parent exited normally, the child remained alive, repeated a denied outside
write, wrote its completion receipt and exited normally. This verifies that
specific descendant scenario; it does not qualify every child application.

The actual pinned provider initialized, advertised one tool, created and read
one local board in the owned state directory, and exited with code 0 after
stdin closed. The board's observed mandatory label was low. No model or image
generation was requested. The direct client combines diagnostic and MCP
output and must not be used as a production transport.

The separate `--serve-low` fixture preserves distinct provider stdout and
stderr streams. `probe_fenced_provider_startup.py` configured a signed-out
disposable native home to launch that wrapper through the normal native MCP
command configuration. Two ephemeral chats each received starting/ready
events and a connected catalog with one tool. There were two restricted
launches. Each live backend → wrapper → Node relationship was checked before
and after pinning PID/creation-bound process query/synchronization handles.
No model turn or tool call was sent. The run did not use a real account home.

Native backend shutdown ended both wrappers and both Node processes with
exit code 1. No wrapper exit receipts were written. These were observed
terminal process handles, not graceful transport drains. Query handles did
not retain or change the native job policy. A product registry must receive
launch evidence before forwarding work and cannot depend on a wrapper's
shutdown callback to report completion.

## Registered state namespace

`ProviderStateStore` now prepares one stable directory, generation and private
restricting SID per registered profile. It is not selected by the installed
provider launch path. The current wrapper still uses disposable state; actual
provider sharing across chats has not been qualified against this store.

Namespace reservations share the ownership ledger transaction with managed
project admission. A new reservation is rejected if its proposed state folder
overlaps an existing checkout. Pending and ready reservations both reject
project/model/tool/command admission in the state folder or an ancestor. The
ledger advances to schema 7 only when the first reservation is made; older
helpers reject that version instead of dropping the reservations. Registries
without provider state remain at schema 6. No installed ledger was migrated.

The reservation is persisted before filesystem preparation. Failure leaves
that exact pending generation reserved; a subsequent call does not silently
replace it. Ready state requires its saved volume/file identity, exact protected
directory ACL and inheritable low mandatory label. Acquisition checks those
properties and holds read-access directory handles without delete sharing for
the directory and its ancestors through the registry root. Metadata-only
handles did not prevent rename in the first test; requesting actual read access
corrected that observed failure. A caller must retain the lease through the
provider lifetime. This pins directories, not every file or hard-link alias.

The 38 focused checks cover state retention after store reopen, distinct
account SIDs/objects, caller-copy isolation, directory/ancestor rename refusal,
all current managed admission paths, interrupted preparation, changed or
missing directory objects, altered permissions, malformed completion evidence,
schema downgrade/loss refusal and a concurrent project/allocation race with
one winner. They use disposable registered profiles and native filesystem
permissions; no real account configuration, hook trust or process changed.

## Counterexample and compatibility limits

The `--node-alias` fixture intentionally creates a hard link outside state to
one of state's files before launch. The two paths were verified to have the
same volume/file identity and link count 2. The restricted Node successfully
wrote that outside alias. Its private SID has access to the underlying object
regardless of which path reaches it. `aliasLimitationObserved: true` means
the counterexample was reproduced, not that namespace confinement passed.
The protected sentinel files remained unchanged. A Node attempt to create an
outside-target junction inside state returned EPERM; no junction traversal
claim is made from that failed creation.

This is why a checked state-directory string plus a restricted token cannot
justify a broad path-isolation claim. Actual profile state registration must
account for relevant physical aliases under the managed-workflow boundary.
This counterexample does not expand the product scope into general isolation
from every external same-user filesystem operation.

Other limits observed during development:

- The restricted .NET child did not reach its report. An unrestricted control
  did. .NET child compatibility is unqualified.
- An `icacls.exe` child attempt hung before a report. The exact owned fixture
  Node was identified by command, PID and creation time and stopped; no real
  account/provider process was stopped. The ACL check now uses a synchronous
  syscall under a verified impersonated token.
- A named window station was denied; attempting a new unnamed station found
  an existing station. The working fixture instead preopens limited rights
  to the existing station and creates a private nonvisible desktop. No
  existing station/desktop ACL is changed. Only explicit GUI and stdio handles
  are inherited.
- File hashes are checked before launch. Loaded-module attestation and
  race-resistant component pinning remain unqualified.
- Reads remain available with the user's normal read permissions. This does
  not establish cross-account secret isolation against malicious providers.
- Each launch currently has disposable private state. Production must keep
  the intended per-account state/locking semantics across multiple chats;
  disposable per-launch state is not that implementation.

## Reproduction

Build development tools into a separate directory; do not overwrite immutable
installed hook components:

```powershell
.\build-probe.ps1 -OutputDirectory "$PWD\artifacts\provider-write-fence\all-probes"
$probe = "$PWD\artifacts\provider-write-fence\all-probes\ProviderFenceProbe.exe"
& $probe --node-low <absolute-pinned-node>
& $probe --node-alias <absolute-pinned-node>
& $probe --provider-low <absolute-pinned-node> <absolute-pinned-provider-bundle>
python tools/probe_fenced_provider_startup.py --core <absolute-pinned-core> --wrapper $probe --node <absolute-pinned-node> --bundle <absolute-pinned-provider-bundle>
```

The native startup probe retains its disposable home/result; wrapper receipts
and state remain in their newly owned temporary roots. Logs are retained
locally under `artifacts/provider-write-fence`, outside Git. No credentials or
vendor source are included. These native probes are separate from the last
943-check product regression checkpoint; they do not increase that count.

Before enabling an infrastructure classification, the real profile-specific
launch and immutable source binding, appropriate physical state reservation,
complete managed admission/activity coverage and actual two-account workflow
still need qualification. Unknown providers and uncertain work preserve the
current owner.
