param([ValidateSet('beta')][string]$Profile = 'beta', [string]$Project)
$ErrorActionPreference = 'Stop'
$package = Get-AppxPackage -Name OpenAI.Codex | Sort-Object Version -Descending | Select-Object -First 1
if (-not $package) { throw 'The official Codex Desktop package is not installed.' }
$profileRoot = Join-Path $env:LOCALAPPDATA "CodexDock\feasibility\$Profile"
$start = [Diagnostics.ProcessStartInfo]::new()
$start.FileName = Join-Path $package.InstallLocation 'app\ChatGPT.exe'
$start.UseShellExecute = $false
$start.WindowStyle = [Diagnostics.ProcessWindowStyle]::Hidden
$start.Arguments = '--user-data-dir="' + (Join-Path $profileRoot 'web') + '"'
if ($Project) { $start.Arguments += ' --open-project "' + $Project + '"' }
$start.Environment['CODEX_HOME'] = Join-Path $profileRoot 'codex'
$start.Environment['CODEX_ELECTRON_USER_DATA_PATH'] = Join-Path $profileRoot 'app'
$start.Environment['CODEX_SQLITE_HOME'] = Join-Path $profileRoot 'codex\sqlite'
$process = [Diagnostics.Process]::Start($start)
[pscustomobject]@{Profile=$Profile;LaunchProcessId=$process.Id}
