# Restart recovery

**Deferred with checkout coordination on 16 December 2026.** This document
preserves ownership-recovery research. Normal launcher restart/adoption is
independent of this feature. See [current scope](progress.md).

An old account root can exit while a descendant keeps writing. If Dock then
loses the original process-group observer, reopening an empty job by name
does not identify the original object. Those records must remain unresolved
until a separate lifetime boundary can be established.

The current development source records a conservative Windows restart
witness in `%LOCALAPPDATA%/CodexDock/machine-lifetimes.json`. It records the
account, native generation, runtime and group identities with a qualified
machine observation. A later observation retires that exact local process
lifetime only when the installation fingerprint matches, the boot sequence
advances, and the 64-bit uptime is lower than the saved observation.

Microsoft documents [BootId as an OS-loader boot-attempt sequence](https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/ntddk/ns-ntddk-kuser_shared_data)
and [GetTickCount64 as time since system startup](https://learn.microsoft.com/en-us/windows/win32/api/sysinfoapi/nf-sysinfoapi-gettickcount64).
[Windows time includes sleep and hibernation](https://learn.microsoft.com/en-us/windows/win32/sysinfo/windows-time).
The reader is qualified only for native x64 Windows 10.0.26300. It verifies
the shared-page build/architecture fields and samples its boot sequence
around the Win32 uptime query. Other layouts or unavailable data provide
no restart proof. The installation GUID is stored only as a SHA-256
fingerprint; it is not an account credential and is not printed by inspection.

Sampling occurs inside the witness file's cross-process transaction. An old
sample cannot overtake a new one and impersonate a reset. Same-boot readings,
an advanced sequence without reset uptime, regressed/wrapped sequences,
another installation, malformed receipts and missing initialized data remain
unknown. If Dock starts after the new boot's uptime already exceeds the old
witness, that comparison supplies no proof. A later witness is recorded;
another verified restart boundary may be necessary. Wall-clock time, process
absence and heartbeat age do not release ownership.

Restart receipts are separate from the native startup journal. They do not
fabricate `KernelDrained`, clear a guard gap, or rewrite an incomplete startup
as successfully tracked. Older binaries ignore the new evidence and retain
their earlier conservative behavior. A fresh account generation still needs
its own guarded startup and lifetime evidence.

A receipt can satisfy historical process coverage, including an old
incomplete launch, because it proves that lifetime cannot retain local
processes. It does not mark a command successful or a model finished.
Reconciliation of an older native command still requires matching terminal
command metadata plus its exact saved process/generation/runtime identity.
Model, approval, child, unresolved legacy-command and uncertainty barriers
are preserved. Handoff remains explicit, requires the destination's normal
readiness and refreshed trust, and checks current generations separately.

No restart, Quit, cancellation or process termination is issued by this
feature. Existing work can continue while the witness is recorded. Do not
restart Windows while work needs to remain running merely to test recovery.

All 943 regression checks and the native process-group probe passed. The
39 focused checks include serialized sampling, changed identities, missing
or invalid data, an incomplete old startup, a fresh guarded generation,
independent command completion and an explicit broker transfer. Restart
transitions in these tests use a controlled clock contract, not a physical
host restart. The actual reader returned boot sequence 67; the latest
Kernel-Boot event 20 records previous boot 66. This corroborates the local
layout but does not establish completed live restart acceptance. Actual
Desktop restart/recovery, unresolved legacy activity and running-account
provider completion remain outstanding.

The tested companion was deployed while both signed-in accounts and their
persistent backend processes kept their exact creation identities. It
recorded seven existing native lifetimes on boot 67 and retired none. This
prepares evidence for a later boundary; it does not unlock the installed
profile's old activity on the current boot.
