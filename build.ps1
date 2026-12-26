param([switch]$Test, [string]$OutputDirectory = (Join-Path $PSScriptRoot 'bin'), [switch]$LegacyTools)
$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
New-Item -ItemType Directory -Force -Path $outputDirectory | Out-Null
$references = @('/r:System.Web.Extensions.dll','/r:System.Drawing.dll','/r:System.Windows.Forms.dll','/r:System.Management.dll','/r:System.Core.dll','/r:System.Net.Http.dll','/r:System.Runtime.Serialization.dll','/r:System.Xml.dll')
$dockIcon = Join-Path $PSScriptRoot 'assets\CodexDock.ico'
$dockIconResource = "/resource:$dockIcon,CodexDock.Icon"
$sources = @(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -Filter '*.cs' | ForEach-Object FullName)
& $compiler /nologo /target:winexe /platform:x64 "/win32manifest:$PSScriptRoot\app.manifest" "/win32icon:$dockIcon" $dockIconResource @references "/out:$outputDirectory\CodexDock.exe" @sources
if ($LASTEXITCODE -ne 0) { throw 'Launcher compilation failed.' }
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'app.config') -Destination (Join-Path $outputDirectory 'CodexDock.exe.config') -Force
$hookSources = @($sources | Where-Object { [IO.Path]::GetFileName($_) -ne 'Program.cs' })
& $compiler /nologo /target:exe /platform:x64 /define:LAUNCHER_CLEANUP_ONLY @references "/out:$outputDirectory\DockCleanup.exe" @hookSources "$PSScriptRoot\tools\ManagedSetupProgram.cs"
if ($LASTEXITCODE -ne 0) { throw 'Legacy hook cleanup compilation failed.' }
foreach ($program in 'CodexDock.exe','DockCleanup.exe') {
    & "$PSScriptRoot\installer\Sign.ps1" -Path (Join-Path $outputDirectory $program) | Out-Host
}
if ($Test -or $LegacyTools) {
& $compiler /nologo /target:exe /platform:x64 @references "/out:$outputDirectory\DockHook.exe" @hookSources "$PSScriptRoot\tools\HookProgram.cs"
if ($LASTEXITCODE -ne 0) { throw 'Ownership hook compilation failed.' }
& $compiler /nologo /target:exe /platform:x64 @references "/out:$outputDirectory\DockSetup.exe" @hookSources "$PSScriptRoot\tools\ManagedSetupProgram.cs"
if ($LASTEXITCODE -ne 0) { throw 'Managed setup compilation failed.' }
& $compiler /nologo /target:exe /platform:x64 @references "/out:$outputDirectory\DockEnroll.exe" @hookSources "$PSScriptRoot\tools\EnrollmentProgram.cs"
if ($LASTEXITCODE -ne 0) { throw 'Command enrollment helper compilation failed.' }
}
if ($Test) {
    $testSources = @($sources | Where-Object { [IO.Path]::GetFileName($_) -ne 'Program.cs' })
    $testFiles = @(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'tests') -Filter '*.cs' | ForEach-Object FullName)
    & $compiler /nologo /target:exe /platform:x64 $dockIconResource @references "/out:$outputDirectory\DockTests.exe" @testSources @testFiles
    if ($LASTEXITCODE -ne 0) { throw 'Test compilation failed.' }
    & "$outputDirectory\DockTests.exe"
    if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }
    & $compiler /nologo /target:exe /platform:x64 /r:System.Core.dll "/out:$outputDirectory\JobProbe.exe" "$PSScriptRoot\src\ProcessGroup.cs" "$PSScriptRoot\src\JobCompletionPort.cs" "$PSScriptRoot\tools\JobProbe.cs"
    if ($LASTEXITCODE -ne 0) { throw 'Process-group probe compilation failed.' }
    & "$outputDirectory\JobProbe.exe"
    if ($LASTEXITCODE -ne 0) { throw 'Process-group probe failed.' }
}
