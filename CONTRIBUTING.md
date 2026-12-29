# Contributing to Codex Dock

Use Windows x64 with .NET Framework 4.8. Start from main, make a focused branch, and open a pull request describing your tests and any limitations.

```powershell
.\build.ps1 -Test
.\bin\CodexDock.exe
```

The tests use temporary directories, processes, junctions and Windows UI controls. Use a disposable Windows environment for installer lifecycle tests, which install and remove machine-wide software. To build setup with .NET 8 or later, run `.\build-setup.ps1 -Version 0.2.1`. The build fetches pinned WiX packages. Use `.\package.ps1` for the portable ZIP.

Keep all examples fictional. Never commit profile homes, credentials, local caches, downloaded installers or private project names. Test profile changes with a non-sensitive workspace. Verify that opening and closing one profile leaves the other running. Report security issues [privately](SECURITY.md).

## Releases

Update the assembly version in src/DockUpdate.cs, changelog and compatibility notes. After Windows CI passes, push a matching vMAJOR.MINOR.PATCH tag for stable or append -preview for a prerelease. CI checks the binary version and tests upgrades before publishing. The legacy installer fixture in tests/installer-014 reproduces the old nested-folder layout without any history dependency.

Hosted builds are unsigned. On a trusted Windows build machine with SignTool on PATH and a code-signing certificate in the current user's store, set DOCK_SIGN_THUMBPRINT to its thumbprint and run the builds above. The scripts sign and timestamp the program files before packaging, the MSI before embedding, and the final setup executable. Verify the signatures before distribution. Never upload a private key to the repository.
