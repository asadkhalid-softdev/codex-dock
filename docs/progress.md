# Progress and remaining work

**The user explicitly deferred checkout coordination
and authorized removal of Dock's hooks.** The active goal is now the two-account
Windows launcher: independent sign-ins/windows and background work, profile
restore/tray controls, account photos/icons and practical resource use.

Checkout ownership, automatic collision blocking, handoff, provider fencing and
their advanced recovery work are deferred, not completed and not current release
criteria. Their source/tests and historical evidence are retained. The normal
launcher and shortcuts do not start their broker or consult their metadata.

## 0.2.1 recovery checks

After a Store update from Desktop 26.1218.6710.0 to 26.1218.14179.0,
Windows returned activation error 14001 for the retired executable.
The verified new package restored the original isolated window in the
same process. Quit then stopped that profile normally from the background.
The user confirmed chats and background restore after reopening on the
new build. The default profile retained its process and window throughout.

## Release 0.2.0

Local compatibility checks, optional GitHub release notifications, public documentation and separate stable and preview publishing. See the [roadmap](../README.md#roadmap) for current priorities.

## Stable release 0.1.6

The stable release reuses the 0.1.6 preview installer and app binaries. Existing
0.1.6 preview users can keep their installation. The portable ZIP has updated
documentation and package metadata. For 1.0, target automatic compatibility
management and independent testing on additional Windows PCs.

## Current checkpoint

- After a Store update, Windows reported a missing side-by-side assembly for
  Desktop 26.1215.5372.0. The isolated profile could keep running but its
  hidden window could no longer reopen through that executable. With approval,
  only that profile was stopped. The new launcher opened the saved profile on
  Desktop 26.1218.6710.0 / primary runtime 26.1221.1159.0. The user confirmed
  the account, chats and close-to-background restore. The default process stayed running.
- The new pair is launcher-only. The previous pair retains its own asset checks.
  All 1,103 checks and the process-group probe passed with periodic discovery
  available when Windows denied the process event subscription.

- Two distinct signed-in profiles, row open/focus, native background continuity,
  restore, per-profile Quit and Dock tray behavior have live evidence.
- The user confirmed both profiles respond to “hi” with hooks disabled.
- All 20 exact Dock hooks were removed from the two test profiles. Both
  registrations now report uninstalled, zero owned definitions remain, and the
  managed-mode marker is absent. Profile/ownership/recovery file hashes were
  unchanged. No unrelated hook or global enablement/trust setting was changed.
- Normal startup/shortcuts now use the launcher-only factory. The normal window
  and tray have no checkout controls; no broker or checkout warning is created.
- Normal build/package has a cleanup-only utility, without hook installation
  tools. Legacy tools are restricted to test/development builds.
- The launcher-only checkpoint passed 1,047 checks and the native process-group
  probe, including 9 new separation/cleanup checks. It was deployed without
  restarting either account or its backend. No broker descriptor remains.
- The user confirmed the Checkouts controls/warning are gone and both profiles
  still open from Dock and respond to “hi” after the hook removal.
- The default account opens through its Windows app registration. Dock accepts
  Desktop 26.1215.5372.0 / primary runtime 26.1218.836.0 for isolated launch.
  Windows removed an older assembly manifest while The isolated profile was
  still running on 26.1209.5187.0, preventing its native restore hop. The
  companion update preserved both account processes. The old process failed
  to quit normally. After user approval, it was force-closed and Dock opened
  The isolated profile on the current build with its saved profile directory.

The aggregate test suite includes retained deferred-feature tests; its count
is not proof of every active live workflow. Local evidence remains under
`artifacts`, including `unavailable-broker`, `runtime-restore`, `provider-state`
and the new `launcher-only` checkpoint. Those ignored files are not packaged.
Further UI acceptance is manual at the user's request.

## Shared workspace

- Implemented the Dock tab, global title search, local project and section
  discovery, shared section organization, and account-specific chat routing.
- Running turns are read from each profile's current backend lifetime and
  shown under **In progress**. Fixture tests cover stale and completed turns,
  scope filtering, cross-profile photo badges and narrow-width search layout.
- Verified live index discovery with both signed-in profiles, including two
  active turns at once. The isolated profile's turn completed while both
  backends stayed alive, and the index cleared its running status. Both cached
  photos match the corresponding signed-in profiles.
- The user closed The isolated profile's window, then selected an isolated chat
  in Shared workspace. Dock restored that profile and opened the exact chat.
- The user confirmed that a default profile result opened the exact chat in default profile.
  While viewing as default profile, they also confirmed that isolated's running chat
  appeared under **In progress** with its profile photo and left that group
  after the turn completed.
- The shared workspace build passed 1,073 aggregate checks and the native
  process-group probe. Light and dark renders were reviewed, including a
  560 × 450 minimum-size dark window.
- Workspace hover updates now paint only the affected rows in a buffer. The
  sidebar has a draggable divider, project and section headings can collapse,
  and section creation is available from the Sections context menu. The user
  confirmed that the installed build stopped flickering and that the divider
  and collapsible headings work. The updated build passed 1,086 checks and
  the native process-group probe.

## Active remaining work

### 1. Verify account launches after the Desktop/runtime update

- [x] Confirm the default account reopens from Dock after a full quit through
  the registered Windows launch path, with the isolated account running.
- [ ] Qualify the isolated profile's launch flags, frontend/backend homes,
  login persistence, instance routing and native background behavior.
- [ ] Verify cold launch/restore without duplicates while respecting the two
  account cap. Account Quit/reopen testing must be manual when work is safe.
- [x] Add the installed Desktop/runtime pair and verified bundled asset hashes
  for launcher-only use.
- [x] Verify the installed Dock can start The isolated profile on the current
  build using its saved isolated directory while the default account runs.
- [x] Confirm tray Quit on a hidden isolated profile window with the updated
  restore-first, background shutdown path. The account exited and Dock showed
  Stopped while the default account kept running.

### 2. Finish account lifecycle isolation

- [ ] Verify token refresh, logout/relogin, browser account selection and login
  callback routing independently for the two real accounts.
- [ ] Confirm one account's sign-in changes leave the other's identity, threads
  and running work intact, without logging or copying credentials.

### 3. Verify notifications and links

- [ ] Ensure notification clicks/deep links target the intended account/window.
- [ ] Check that approval prompts remain discoverable for hidden account windows.

### 4. Finish visual acceptance

- [ ] Confirm both taskbar icons, avatar placement on the left, normal overlays,
  grouping, pinning and relaunch behavior.
- [ ] Inspect full dark-theme and mixed-DPI/resizing behavior, including menus,
  text, controls and restored-window responsiveness.
- [x] Confirm the updated launcher has no checkout controls/warnings and both
  profiles still open and send messages after exact Dock hook removal.

### 5. Measure performance

- [ ] Record comparable one/two-profile idle/active CPU and RAM, Dock overhead
  and window-open times. The earlier 30-second sample is partial evidence.
- [ ] Verify equal priority and continued progress while the other account is
  idle/busy, using flexible resources rather than equal fixed quotas.

### 6. Finish package and complete-workflow acceptance

- [x] Verify the launcher-only preview ZIP allowlist includes the cleanup-only utility and no
  hook/setup/enrollment runtime, with accurate docs/manifest.
- [x] Build a per-user Windows MSI with MIT License acceptance, a folder picker,
  maintenance mode, Start and desktop shortcuts, and downgrade protection.
- [x] Verify MSI installation to a custom folder, upgrade in place, repair,
  downgrade rejection, and uninstall with a profile-data sentinel intact.
  See the Windows preflight run.
- [x] Verify that the published 0.1.3 MSI opens its maintenance wizard after
  installation. On a PC with Dock installed on a secondary drive, ordinary
  Repair logged error 1926 when setting rollback file permissions. An elevated
  repair under the same Windows account completed with no 1926 warnings.
- [x] Install the published 0.1.4 setup EXE on a secondary drive and reopen it
  for maintenance. Windows Installer logged successful installation and
  reconfiguration. The Windows preflight run
  also verified repair, removal, and upgrades with the machine-wide installer.
- [ ] Confirm the current Store Desktop/runtime pair on a clean Windows PC
  and complete a two-account walkthrough using that installation.
- [x] Use the exact folder selected in setup. The Windows tests verified a
  direct install to a selected folder and relocation from a nested 0.1.4
  install without touching the profile-data fixture. See the release run.
- [ ] Sign the setup EXE and MSI before broader public distribution.
- [ ] Check setup, update, and removal with real accounts and existing
  configuration.
- [ ] Complete the manual two-account demonstration: concurrent work in separate
  folders/worktrees, close/restore each window, companion failure/restart without
  duplicate accounts, and Quit of one account without stopping the other's work.
- [ ] Deliver the tested package and keep its version/evidence/limitations
  aligned with the README.

## Deferred work — not part of current acceptance

- Automatic checkout collision admission and explicit ownership handoff.
- Complete model/tool/approval/interactive/descendant coverage for handoff.
- Persistent provider classification, restricted launches and registered state.
- Historical native-lifetime/Windows-restart reconciliation for checkout release.
- Reinstalling, trusting or enabling checkout hooks.

Revisit these only if the user requests checkout coordination again. No full
filesystem-isolation guarantee is part of the launcher.
