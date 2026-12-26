param([string]$OutputDirectory = (Join-Path $PSScriptRoot 'artifacts\packages'), [switch]$Test, [ValidateSet('stable','preview','development')][string]$Channel = 'development')
$ErrorActionPreference = 'Stop'

# Build fresh, then copy only named program/document files. Account data,
# local research, generated profile icons, and credentials are outside the payload.
$packageOutput = [IO.Path]::GetFullPath($OutputDirectory)
[IO.Directory]::CreateDirectory($packageOutput) | Out-Null
$packageName = 'CodexDock-' + $Channel + '-' + [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmssfff') + '-' + [Guid]::NewGuid().ToString('N').Substring(0,8)
$packageStage = Join-Path $packageOutput $packageName
$packageBuild = Join-Path $packageOutput ($packageName + '-build')
$packageArchive = Join-Path $packageOutput ($packageName + '.zip')
if ((Test-Path -LiteralPath $packageStage) -or (Test-Path -LiteralPath $packageBuild) -or (Test-Path -LiteralPath $packageArchive)) { throw 'Package target already exists.' }
[IO.Directory]::CreateDirectory($packageStage) | Out-Null
& (Join-Path $PSScriptRoot 'build.ps1') -OutputDirectory $packageBuild -Test:$Test

$payload = [ordered]@{
    'CodexDock.exe' = Join-Path $packageBuild 'CodexDock.exe'
    'CodexDock.exe.config' = Join-Path $packageBuild 'CodexDock.exe.config'
    'DockCleanup.exe' = Join-Path $packageBuild 'DockCleanup.exe'
    'LICENSE' = Join-Path $PSScriptRoot 'LICENSE'
    'SECURITY.md' = Join-Path $PSScriptRoot 'SECURITY.md'
    'CONTRIBUTING.md' = Join-Path $PSScriptRoot 'CONTRIBUTING.md'
    'CHANGELOG.md' = Join-Path $PSScriptRoot 'CHANGELOG.md'
    'installer/WiX-MS-RL.txt' = Join-Path $PSScriptRoot 'installer/WiX-MS-RL.txt'
    'assets/screens/accounts.png' = Join-Path $PSScriptRoot 'assets/screens/accounts.png'
    'assets/screens/workspace.png' = Join-Path $PSScriptRoot 'assets/screens/workspace.png'
    'assets/screens/activity.png' = Join-Path $PSScriptRoot 'assets/screens/activity.png'
    'README.md' = Join-Path $PSScriptRoot 'README.md'
    'assets/readme-banner.png' = Join-Path $PSScriptRoot 'assets/readme-banner.png'
    'docs/setup.md' = Join-Path $PSScriptRoot 'docs/setup.md'
    'docs/validation.md' = Join-Path $PSScriptRoot 'docs/validation.md'
    'docs/progress.md' = Join-Path $PSScriptRoot 'docs/progress.md'
    'docs/harness-integration.md' = Join-Path $PSScriptRoot 'docs/harness-integration.md'
    'docs/restart-recovery.md' = Join-Path $PSScriptRoot 'docs/restart-recovery.md'
    'docs/provider-write-fence.md' = Join-Path $PSScriptRoot 'docs/provider-write-fence.md'
    'docs/command-tracking.md' = Join-Path $PSScriptRoot 'docs/command-tracking.md'
}
foreach ($entry in $payload.GetEnumerator()) {
    $destination = Join-Path $packageStage $entry.Key
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($destination)) | Out-Null
    [IO.File]::Copy($entry.Value,$destination,$false)
}
$startHere = @'
Codex Dock for Windows

Extract this complete folder to a separate program directory, for example
%LOCALAPPDATA%\Programs\CodexDock-portable, and run CodexDock.exe.
Keep CodexDock.exe.config beside it. Windows x64, .NET Framework 4.8, and the
compatible official Codex Desktop installation are required.

Open the default account from Accounts, or select Add account to sign in
in a second Codex window. Open Shared workspace to search local projects,
sections, and chats. Use separate folders/worktrees for concurrent edits.
DockCleanup.exe --remove profile-id can remove exact registered Dock hooks
left by an older preview; it cannot install or trust hooks.

Read docs/setup.md for sign-in, tray behavior, recovery, update, and removal.
Read docs/progress.md for current features and unfinished acceptance checks.
Exit Dock before removing its program folder. Removing this folder preserves
account data; leave %LOCALAPPDATA%\CodexDock and all profile homes intact.
Any separately configured development hooks require deliberate scoped cleanup.
'@
[IO.File]::WriteAllText((Join-Path $packageStage 'START-HERE.txt'),$startHere,[Text.UTF8Encoding]::new($false))

$sourceCommit = (& git -C $PSScriptRoot rev-parse HEAD).Trim()
if ($LASTEXITCODE -ne 0) { throw 'Cannot identify package source commit.' }
$sourceChanges = @(& git -C $PSScriptRoot status --porcelain --untracked-files=normal)
if ($LASTEXITCODE -ne 0) { throw 'Cannot identify package source changes.' }
$files = @($payload.Keys) + 'START-HERE.txt'
$manifest = [ordered]@{
    schema = 1
    product = 'Codex Dock'
    channel = $Channel
    sourceCommit = $sourceCommit
    sourceDirty = $sourceChanges.Count -gt 0
    checksRunByPackager = [bool]$Test
    executionOwner = 'Codex harness'
    productionCheckoutProtection = $false
    managedSetupAvailable = $false
    legacyHookCleanupAvailable = $true
    liveAcceptanceComplete = $false
    files = @($files | ForEach-Object {
        $file = Get-Item -LiteralPath (Join-Path $packageStage $_)
        [ordered]@{ path = $_; bytes = $file.Length; sha256 = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant() }
    })
}
[IO.File]::WriteAllText((Join-Path $packageStage 'package-manifest.json'),($manifest | ConvertTo-Json -Depth 6),[Text.UTF8Encoding]::new($false))

Add-Type -AssemblyName System.IO.Compression.FileSystem
Add-Type -AssemblyName System.IO.Compression
# Older .NET Framework hosts can emit backslashes from CreateFromDirectory.
# Supply canonical ZIP entry names explicitly on both PowerShell versions.
$writer = [IO.Compression.ZipFile]::Open($packageArchive,[IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($path in @($files) + 'package-manifest.json') {
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($writer,(Join-Path $packageStage $path),($packageName + '/' + $path.Replace('\','/')),[IO.Compression.CompressionLevel]::Optimal) | Out-Null
    }
} finally { $writer.Dispose() }
# Verify delivered bytes, not just the staging directory.
$archive = [IO.Compression.ZipFile]::OpenRead($packageArchive)
try {
    if ($archive.Entries.Count -ne $files.Count + 1) { throw 'Unexpected archive contents.' }
    foreach ($file in $manifest.files) {
        $entry = $archive.GetEntry($packageName + '/' + $file.path)
        if ($null -eq $entry -or $entry.Length -ne $file.bytes) { throw 'Archive entry is missing or changed.' }
        $stream = $entry.Open()
        $hash = [Security.Cryptography.SHA256]::Create()
        try { $actual = [BitConverter]::ToString($hash.ComputeHash($stream)).Replace('-','').ToLowerInvariant() }
        finally { $hash.Dispose(); $stream.Dispose() }
        if ($actual -ne $file.sha256) { throw 'Archive entry hash mismatch.' }
    }
} finally { $archive.Dispose() }
[pscustomobject]@{ Archive=$packageArchive; Stage=$packageStage; SourceCommit=$sourceCommit; SourceDirty=$manifest.sourceDirty; Sha256=(Get-FileHash -LiteralPath $packageArchive).Hash.ToLowerInvariant() }
