param([string]$OutputDirectory = (Join-Path $PSScriptRoot 'bin'))
$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
New-Item -ItemType Directory -Force -Path $outputDirectory | Out-Null
& $compiler /nologo /target:exe /r:System.Web.Extensions.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll "/out:$outputDirectory\WindowProbe.exe" "$PSScriptRoot\src\Native.cs" "$PSScriptRoot\src\TaskbarIdentity.cs" "$PSScriptRoot\tools\WindowProbe.cs"
if ($LASTEXITCODE -ne 0) { throw 'Probe compilation failed.' }
& $compiler /nologo /target:exe /platform:x64 /r:System.Web.Extensions.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll "/out:$outputDirectory\TaskbarProbe.exe" "$PSScriptRoot\src\Native.cs" "$PSScriptRoot\src\TaskbarIdentity.cs" "$PSScriptRoot\tools\TaskbarProbe.cs"
if ($LASTEXITCODE -ne 0) { throw 'Taskbar probe compilation failed.' }
& $compiler /nologo /target:exe /r:System.Web.Extensions.dll "/out:$outputDirectory\HookProbe.exe" "$PSScriptRoot\tools\HookProbe.cs"
if ($LASTEXITCODE -ne 0) { throw 'Hook probe compilation failed.' }
& $compiler /nologo /target:exe /platform:x64 /r:System.Web.Extensions.dll /r:System.Windows.Forms.dll "/out:$outputDirectory\TaskEnrollmentProbe.exe" "$PSScriptRoot\src\Native.cs" "$PSScriptRoot\src\ProcessGroup.cs" "$PSScriptRoot\src\JobCompletionPort.cs" "$PSScriptRoot\tools\EnrollmentRecord.cs" "$PSScriptRoot\tools\TaskEnrollmentProbe.cs"
if ($LASTEXITCODE -ne 0) { throw 'Task enrollment probe compilation failed.' }
& $compiler /nologo /target:exe /platform:x64 /r:System.Web.Extensions.dll /r:System.Windows.Forms.dll "/out:$outputDirectory\TaskObserverProbe.exe" "$PSScriptRoot\src\Native.cs" "$PSScriptRoot\src\ProcessGroup.cs" "$PSScriptRoot\src\JobCompletionPort.cs" "$PSScriptRoot\tools\EnrollmentRecord.cs" "$PSScriptRoot\tools\TaskObserverProbe.cs"
if ($LASTEXITCODE -ne 0) { throw 'Task observer probe compilation failed.' }
& $compiler /nologo /target:exe /platform:x64 /r:System.Core.dll /r:System.Web.Extensions.dll /r:System.Windows.Forms.dll "/out:$outputDirectory\EnrollmentPipeProbe.exe" "$PSScriptRoot\src\Native.cs" "$PSScriptRoot\src\LocalEnrollmentPipe.cs" "$PSScriptRoot\tools\EnrollmentPipeProbe.cs"
if ($LASTEXITCODE -ne 0) { throw 'Enrollment pipe probe compilation failed.' }
& $compiler /nologo /target:exe /platform:x64 /r:System.Web.Extensions.dll "/out:$outputDirectory\EnrollmentFileProbe.exe" "$PSScriptRoot\tools\EnrollmentFileProbe.cs"
if ($LASTEXITCODE -ne 0) { throw 'Enrollment file probe compilation failed.' }
$fixtureSources = @(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -Filter '*.cs' | Where-Object Name -ne 'Program.cs' | ForEach-Object FullName)
& $compiler /nologo /target:exe /platform:x64 /r:System.Web.Extensions.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Management.dll /r:System.Core.dll /r:System.Net.Http.dll "/out:$outputDirectory\CommandBrokerProbe.exe" @fixtureSources "$PSScriptRoot\tools\CommandBrokerProbe.cs"
if ($LASTEXITCODE -ne 0) { throw 'Command broker fixture compilation failed.' }
& $compiler /nologo /target:exe /platform:x64 /r:System.Web.Extensions.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Management.dll /r:System.Core.dll /r:System.Net.Http.dll "/out:$outputDirectory\TurnCompletionProbe.exe" @fixtureSources "$PSScriptRoot\tools\TurnCompletionProbe.cs"
if ($LASTEXITCODE -ne 0) { throw 'Turn completion probe compilation failed.' }
& $compiler /nologo /target:exe /platform:x64 /r:System.Web.Extensions.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll "/out:$outputDirectory\LifetimeProbe.exe" "$PSScriptRoot\src\Native.cs" "$PSScriptRoot\tools\LifetimeProbe.cs"
if ($LASTEXITCODE -ne 0) { throw 'Lifetime probe compilation failed.' }
& $compiler /nologo /target:exe /platform:x64 /r:System.Web.Extensions.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Management.dll /r:System.Core.dll /r:System.Net.Http.dll "/out:$outputDirectory\RuntimeMetricsProbe.exe" @fixtureSources "$PSScriptRoot\tools\RuntimeMetricsProbe.cs"
if ($LASTEXITCODE -ne 0) { throw 'Runtime metrics probe compilation failed.' }
& $compiler /nologo /target:exe /platform:x64 /r:System.Web.Extensions.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Management.dll /r:System.Core.dll /r:System.Net.Http.dll "/out:$outputDirectory\HarnessRelay.exe" @fixtureSources "$PSScriptRoot\tools\HarnessRelayProgram.cs"
if ($LASTEXITCODE -ne 0) { throw 'Harness relay qualification tool compilation failed.' }
& $compiler /nologo /target:exe /platform:x64 /r:System.Web.Extensions.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Management.dll /r:System.Core.dll /r:System.Net.Http.dll "/out:$outputDirectory\HarnessConnectionProbe.exe" @fixtureSources "$PSScriptRoot\tools\HarnessConnectionProbe.cs"
if ($LASTEXITCODE -ne 0) { throw 'Native harness connection tool compilation failed.' }
& $compiler /nologo /target:exe /platform:x64 /r:System.Web.Extensions.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Management.dll /r:System.Core.dll /r:System.Net.Http.dll "/out:$outputDirectory\NativeAccountLifetime.exe" @fixtureSources "$PSScriptRoot\tools\NativeAccountLifetime.cs"
if ($LASTEXITCODE -ne 0) { throw 'Native account lifetime qualification tool compilation failed.' }
& $compiler /nologo /target:exe /platform:x64 /r:System.Core.dll /r:System.Web.Extensions.dll "/out:$outputDirectory\ProviderFenceProbe.exe" "$PSScriptRoot\tools\ProviderFenceProbe.cs"
if ($LASTEXITCODE -ne 0) { throw 'Provider write-fence probe compilation failed.' }
