# Privacy and security

## What Dock accesses

- The default profile normally uses `%USERPROFILE%\.codex`. Isolated profiles have separate Codex home, Electron data and SQLite directories. Anyone using the same Windows login may see both accounts.
- [AccountIdentity](src/AccountIdentity.cs) reads local `auth.json`, including account identifiers, identity claims and an access token. It sends a bearer token and account ID over HTTPS to `chatgpt.com/backend-api/me` and `chatgpt.com/backend-api/profiles/me` to identify the profile. It checks the returned user ID. Photo requests omit the bearer header and permit only the HTTPS hosts listed in `AllowedPhoto` (ChatGPT, OpenAI, Auth0 and Google image hosts).
- [Shared workspace](src/WorkspaceIndex.cs) reads project paths, titles, IDs, sections, pins and activity from local Codex state and history databases and desktop state. Search is local. Emails and avatars can appear on screen. Dock also inspects local window and process metadata to identify running profiles.
- Manual update checks and optional daily checks contact GitHub's public latest-release API with the Dock version in the user agent. GitHub receives the request IP. Dock does not include account details or chats in that request. Dock has no separate analytics service. The official Codex app has its own network behavior.

## Storage and removal

`%LOCALAPPDATA%\CodexDock` holds the profile registry, cached names, emails, avatars and icons, workspace organization, preferences and newly created isolated profiles. Sign-in data can exist inside those profiles. Never share that directory. Adopted profiles may live elsewhere. Uninstalling removes program files and keeps this data. To retire an account, sign out in its own Codex window first. Back up work before removing profile data.

## Reporting a vulnerability

Use [GitHub private vulnerability reporting](https://github.com/asadkhalid-softdev/codex-dock/security/advisories/new) for the latest stable version. Include a minimal reproduction with fictional accounts, affected versions and impact. If private reporting is unavailable, request a private contact through an issue without disclosing details. Never post credentials, raw logs, chat databases, personal screenshots or exploitable details in public issues.
