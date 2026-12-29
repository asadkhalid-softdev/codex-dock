# Setup, updates and removal

Codex Dock is currently a two-account launcher. Checkout ownership, handoff and
provider fencing are deferred. The normal executable starts no checkout
broker, installs no hooks and manages no trust. Use separate folders/worktrees
for concurrent work; Dock does not enforce that separation.

## Set up

Use Windows x64 with .NET Framework 4.8 and a compatible official Codex Desktop
installation. Check the current runtime limits in the [README](../README.md).
The default account uses the installed app's Windows registration. Unknown
Desktop/runtime combinations remain blocked for isolated-profile cold launches.
Already-running isolated profiles can use their separately verified restore path.

Run [CodexDockSetup.exe](https://github.com/asadkhalid-softdev/codex-dock/releases/latest/download/CodexDockSetup.exe).
Windows requests administrator approval before the wizard opens. Accept the
MIT License and choose the exact program folder. The default is
`%ProgramFiles%\CodexDock`. To install to `D:\CodexDock`, enter that full
path. For a fresh install, choose a new or empty folder on a local fixed drive.
The unsigned setup installs the program and shortcuts
for all users. Each Windows user keeps separate profile data.

The [standalone MSI](https://github.com/asadkhalid-softdev/codex-dock/releases/latest/download/CodexDock-Windows-x64.msi)
opens the same wizard and requests elevation when installation starts.
For a portable setup, extract the [Windows x64 ZIP](https://github.com/asadkhalid-softdev/codex-dock/releases/latest/download/CodexDock-Windows-x64.zip)
into a dedicated folder such as `%LOCALAPPDATA%\Programs\CodexDock-portable`.
Keep `CodexDock.exe.config` next to `CodexDock.exe`, then run the executable.

The first launch registers the default profile and adopts recognized isolated
windows without copying credentials. Click an account row to open/focus it.
Add account opens the official sign-in flow in a separate profile. Two slots
are available, including the default profile. Choose the intended browser
account during normal sign-in. Account execution and approvals remain Codex
functions.

Profile settings and photo/icon caches are under `%LOCALAPPDATA%\CodexDock`.
New profiles live there too. Adopted profiles may remain elsewhere; their paths
are recorded in `profiles.json`. The default Codex home is normally
`%USERPROFILE%\.codex`. Keep these data directories when updating/removing Dock.

## Compatibility and updates

While Dock is visible, it checks installed Codex packages locally on startup and every 30 minutes. Isolated launches still verify the files each time. If Windows retires a running package, finish its work before quitting. Check for a supported Dock release before restarting.

Choose **Check for updates** in the Dock tray for a one-time GitHub check. Enable **Check GitHub daily** for automatic notifications while Dock is open. Checks also run on the next launch when enabled. Select the available release in the tray, download setup and exit Dock before upgrading. No update is installed silently.

If Windows removes an older side-by-side assembly (error 14001), Dock can use a verified replacement package to reopen the same background profile. Quit uses that path too. Dock checks the profile directory and process identity before forwarding. It does not force-close the account. Unknown package versions still require a compatibility update.

## Use the tray

- Click a row or choose its tray Open action to restore an account.
- Close the Dock window to hide it to the tray. Choose **Open Codex Dock** to
  reopen it maximized. Exit Dock stops the companion
  while leaving account windows and their work running.
- Close an account window with X for the verified native background behavior.
- Quit account requests the official app's Quit action for that profile. It is
  different from closing or hiding the window.

There is no Checkouts button or checkout ownership tray action in normal mode.
The launcher does not consult the old ownership ledger or managed-mode marker.

## Upgrade from a hook-enabled preview

Installations with a previous Dock hook registration can use the cleanup-only utility:

```powershell
.\DockCleanup.exe --remove <profile-id>
```

Use profile IDs from `%LOCALAPPDATA%\CodexDock\profiles.json`. Repeat only for
profiles with a previous Dock registration. Cleanup matches the registration's
exact command/definition, keeps a backup, preserves unrelated hooks and account
or ownership data, and marks the registration uninstalled. Modified definitions
require review rather than broad deletion. It cannot install or trust hooks.

Do not reinstall experimental Dock hooks for launcher-only use. Global hook
enablement and trust stay at the user's chosen settings; cleanup does not
turn unrelated hooks on or off. If an open account still displays cached old
Dock definitions, refresh its hook configuration manually; no forced account
restart is part of cleanup. Frozen helper files and old recovery records are
retained for rollback/history, not run by the launcher.

## Switch from a per-user preview

1. Exit Dock through its tray menu. Account windows can remain open.
2. Uninstall **Codex Dock** through **Settings → Apps → Installed apps**. If
   the old MSI reports error 1926 during removal, open that exact MSI from an
   administrator terminal under the account that installed it, then choose
   **Remove**.
3. Run **CodexDockSetup.exe**. Choose your exact program folder. Dock reuses
   the saved profiles when you open it.

## Update and recover

Exit Dock through its tray menu. Account windows can remain open.

- **Setup EXE or MSI** Run the new installer to replace an older machine-wide
  version or another build of the same version. The wizard keeps the existing
  install location by default. Run the same setup again to choose **Repair**
  or **Remove**.
  If 0.1.4 installed to `D:\CodexDock\CodexDock`, choose `D:\CodexDock`
  during the upgrade to move the program to that folder.
  Windows Installer blocks a downgrade to an older version.
- **Portable ZIP** Extract the new release into a separate program folder and
  run its executable. A portable copy remains in its extracted folder when
  you switch to the MSI.

Dock reuses the saved profile registry and adopts surviving account windows.

A damaged/missing profile registry with a known backup requires recovery rather
than silent account replacement. Preserve it and restore the correct backup.
Keep authentication files in their original profile directories. Isolated
profiles still require a compatible runtime for cold launch.

### Repair an older per-user preview on a secondary drive

Windows Installer can report error 1926 when it sets permissions on a rollback
file under a secondary drive's `Config.Msi` folder. On an affected PC, a
repair of Dock on that drive succeeded from an elevated terminal under the
same Windows account.

Exit Dock from the tray, open PowerShell as administrator under the account
that installed Dock, and run the same MSI from its download folder.

```powershell
msiexec.exe /i ".\CodexDock-Windows-x64.msi"
```

Choose **Repair** in the maintenance wizard. Windows Installer uses the
registered program folder and keeps rollback available.

## Remove the program

1. Exit Dock through its tray menu. Account windows can remain open.
2. If upgrading from a hook-enabled preview, deliberately remove its exact
   registered hooks with `DockCleanup.exe --remove <profile-id>` first.
3. For an MSI installation, uninstall **Codex Dock** in **Settings → Apps →
   Installed apps**. Windows Installer removes the program and its shortcuts.
   For a portable copy, remove its dedicated program folder and shortcuts you
   created.
4. Keep `%LOCALAPPDATA%\CodexDock`, the default Codex home and adopted profile
   directories to preserve sign-ins and account data.

See [progress](progress.md) for remaining acceptance checks and
[validation](validation.md) for test coverage.
