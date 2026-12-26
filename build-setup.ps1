param(
    [Parameter(Mandatory)]
    [string]$Version,
    [string]$BinaryDirectory,
    [string]$OutputDirectory = (Join-Path $PSScriptRoot 'artifacts\release')
)
$ErrorActionPreference = 'Stop'
$package = & (Join-Path $PSScriptRoot 'build-msi.ps1') -Version $Version -BinaryDirectory $BinaryDirectory -OutputDirectory $OutputDirectory |
    Where-Object { $_.PSObject.Properties.Name -contains 'Installer' } | Select-Object -Last 1
if (!$package) { throw 'MSI build did not return an installer.' }
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$exe = Join-Path ([IO.Path]::GetDirectoryName($package.Installer)) 'CodexDockSetup.exe'
& $compiler /nologo /target:winexe /platform:x64 /r:System.Windows.Forms.dll "/win32manifest:$PSScriptRoot\installer\Setup.manifest" "/win32icon:$PSScriptRoot\assets\CodexDock.ico" "/resource:$($package.Installer),CodexDock-Windows-x64.msi" "/out:$exe" "$PSScriptRoot\installer\Setup.cs"
if ($LASTEXITCODE -ne 0) { throw 'Setup executable compilation failed.' }
& "$PSScriptRoot\installer\Sign.ps1" -Path $exe | Out-Host
[pscustomobject]@{ Setup = $exe; Installer = $package.Installer; Version = $package.Version }
