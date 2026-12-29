![Codex Dock](assets/readme-banner.png)

<div align="center">

**Two Codex accounts. One workspace.**

[![Release](https://img.shields.io/github/v/release/asadkhalid-softdev/codex-dock?color=0f766e)](https://github.com/asadkhalid-softdev/codex-dock/releases/latest)
![Windows x64](https://img.shields.io/badge/Windows-x64-1769aa)
[![Windows tests](https://github.com/asadkhalid-softdev/codex-dock/actions/workflows/windows.yml/badge.svg?branch=main)](https://github.com/asadkhalid-softdev/codex-dock/actions/workflows/windows.yml)
[![Downloads](https://img.shields.io/github/downloads/asadkhalid-softdev/codex-dock/total)](https://github.com/asadkhalid-softdev/codex-dock/releases)
[![MIT](https://img.shields.io/badge/license-MIT-0f766e)](LICENSE)

[**Download for Windows**](https://github.com/asadkhalid-softdev/codex-dock/releases/latest/download/CodexDockSetup.exe) · [MSI](https://github.com/asadkhalid-softdev/codex-dock/releases/latest/download/CodexDock-Windows-x64.msi) · [Portable ZIP](https://github.com/asadkhalid-softdev/codex-dock/releases/latest/download/CodexDock-Windows-x64.zip) · [What's new](CHANGELOG.md)

</div>

> **Unofficial project.** Codex Dock is independently developed. OpenAI does not publish, endorse, or support it.

Codex Dock is a Windows companion for the official Codex Desktop app. Open two accounts in separate windows and browse their local projects, sections, and chats in one shared workspace.

![Shared workspace with local projects, pinned chats and two account emails](assets/screens/workspace.png)

## Quick start

The setup is unsigned. Check [compatibility](#compatibility) and [privacy](SECURITY.md) before installing. You can compare the SHA-256 of your download with SHA256SUMS.txt on the release page.

1. [Install the official ChatGPT desktop app for Windows](https://learn.chatgpt.com/docs/windows/windows-app) and sign in to Codex. Dock uses that installation.
2. Run the [Codex Dock setup for Windows x64](https://github.com/asadkhalid-softdev/codex-dock/releases/latest/download/CodexDockSetup.exe) and approve the administrator prompt. Accept the MIT License and choose the exact destination folder. If you installed the per-user preview through 0.1.3, uninstall that program once before switching. Your account data stays on disk.
3. Open **Codex Dock** from Start or the desktop. Click the default profile to open it. Use **Add account** to open a separate window and sign in to the second account.

The [Windows release](https://github.com/asadkhalid-softdev/codex-dock/releases/latest) also provides the standalone MSI and portable ZIP. See the [setup guide](docs/setup.md) for custom locations, upgrades, repair, and removal.

## How it works

<img src="assets/screens/accounts.png" width="640" alt="Fictional accounts showing an open window and a background session">

- **Accounts** opens or restores each profile. Closing a Codex window with **X** keeps its work running. Use **Quit account** from Dock's tray to stop that profile.
- **Shared workspace** lists local projects, sections, and chats from both profiles. The chat rows and **View as** picker use account emails when available. Press **Ctrl+F** to search by name. Selecting a chat opens it in its owning Codex window.
- **In progress** shows live turns. When the other profile is running a chat, its photo appears beside the chat until the turn ends.
- Drag the workspace divider to resize the sidebar. Click headings to collapse or expand groups. Right-click a chat to organize it in Dock, or right-click **Sections** to add a section.

![Live turns with an avatar beside the other account's task](assets/screens/activity.png)

Screenshots use fictional accounts and projects.

## Privacy and security

Dock reads local Codex sign-in data to fetch account details from ChatGPT and reads local workspace metadata to display chats. Everyone using the same Windows login can see both accounts in Dock. See [data access, storage and security reporting](SECURITY.md).

## Compatibility

**Known limitations.** A Codex Desktop update can prevent a second profile from launching or restoring until Dock supports the new version. Let active tasks finish before quitting an affected profile. Windows may warn about the unsigned installer. Installer tests run on GitHub-hosted Windows runners. Live two-account testing has been limited to one PC.

- **Windows x64**, **.NET Framework 4.8**, and the official Codex Desktop app.
- Version 0.2.1 supports **Desktop 26.1218.14179.0** and **26.1218.6710.0** with **primary runtime 26.1221.1159.0** and the earlier pair 26.1215.5372.0 / 26.1218.836.0. The tray reports local compatibility. The default profile uses Windows app registration.
- Shared workspace reads local chat metadata. Each profile still owns its chats, approvals, and sign-in. Use separate Git worktrees when both accounts are editing the same repository.

The package includes an optional utility for cleaning up hooks installed by older Dock builds. Normal launch uses the account picker and shared workspace without hook setup. See the [setup guide](docs/setup.md#upgrade-from-a-hook-enabled-preview) for legacy cleanup.

## FAQ

**Can I switch the owner of a conversation?** Each chat opens in its original account. Dock brings the lists together and stores its own organization locally.

**How do I update?** Use **Check for updates** in the tray or enable **Check GitHub daily** for optional notifications. You choose when to download and install.

**Does exiting Dock stop Codex?** Exiting Dock leaves Codex running. To stop a profile, use **Quit account**. Removing Dock preserves profile data.

## Roadmap

- Test on additional Windows installations and with standard users.
- Expand compatibility as new Desktop versions arrive.
- Sign Windows releases after publisher verification.

## Contributing

[Report a bug](https://github.com/asadkhalid-softdev/codex-dock/issues/new/choose) · [Discuss an idea](https://github.com/asadkhalid-softdev/codex-dock/discussions) · [Contribution guide](CONTRIBUTING.md)

## Build from source

From the repository on Windows, run:

```powershell
.\build.ps1
.\bin\CodexDock.exe
```

Run `.\build.ps1 -Test` for the regression suite, `.\build-setup.ps1 -Version 0.2.1` to build the setup EXE and MSI, or `.\package.ps1` to build the portable ZIP. The MSI build uses a .NET runtime (8 or later) and downloads the pinned WiX toolset to the local build cache. See [validation](docs/validation.md) and [current status](docs/progress.md) for test coverage and deferred work.

## License

Codex Dock is licensed under the [MIT License](LICENSE).

The Windows installer includes [WiX 5.0.2 components](https://github.com/wixtoolset/wix/tree/aa65968c419420d32e3e1b647aea0082f5ca5b78) under the [Microsoft Reciprocal License](installer/WiX-MS-RL.txt). Copyright © .NET Foundation and contributors.
