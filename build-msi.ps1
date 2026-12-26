param(
    [Parameter(Mandatory)]
    [ValidatePattern('^\d{1,3}\.\d{1,3}\.\d{1,5}$')]
    [string]$Version,
    [string]$BinaryDirectory,
    [switch]$ParentPickerFixture,
    [string]$OutputDirectory = (Join-Path $PSScriptRoot 'artifacts\release')
)
$ErrorActionPreference = 'Stop'
$msiVersion = [version]$Version
if ($msiVersion.Major -gt 255 -or $msiVersion.Minor -gt 255 -or $msiVersion.Build -gt 65535) {
    throw 'Windows Installer accepts versions from 0.0.0 through 255.255.65535.'
}
$wixVersion = '5.0.2'
$toolDirectory = Join-Path $PSScriptRoot "artifacts\installer-tools\wix-$wixVersion"
$packages = [ordered]@{
    'wix' = 'tools\net6.0\any\wix.dll'
    'wixtoolset.ui.wixext' = 'wixext5\WixToolset.UI.wixext.dll'
    'wixtoolset.netfx.wixext' = 'wixext5\WixToolset.Netfx.wixext.dll'
    'wixtoolset.dtf.customaction' = 'tools\WixToolset.Dtf.MakeSfxCA.exe'
    'wixtoolset.dtf.windowsinstaller' = 'lib\net20\WixToolset.Dtf.WindowsInstaller.dll'
}
$toolFiles = @{}
[IO.Directory]::CreateDirectory($toolDirectory) | Out-Null
foreach ($package in $packages.GetEnumerator()) {
    $packageDir = Join-Path $toolDirectory $package.Key
    $toolFiles[$package.Key] = Join-Path $packageDir $package.Value
    if (!(Test-Path -LiteralPath $toolFiles[$package.Key] -PathType Leaf)) {
        $archive = Join-Path $toolDirectory ($package.Key + '.zip')
        $url = "https://api.nuget.org/v3-flatcontainer/$($package.Key)/$wixVersion/$($package.Key).$wixVersion.nupkg"
        Invoke-WebRequest -UseBasicParsing -Uri $url -OutFile $archive -TimeoutSec 60
        Expand-Archive -LiteralPath $archive -DestinationPath $packageDir -Force
    }
}

$workingDirectory = Join-Path $PSScriptRoot ('artifacts\msi-build-' + [guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($workingDirectory) | Out-Null
if (!$BinaryDirectory) {
    $BinaryDirectory = Join-Path $workingDirectory 'bin'
    & (Join-Path $PSScriptRoot 'build.ps1') -OutputDirectory $BinaryDirectory
}
$binaryPath = (Resolve-Path -LiteralPath $BinaryDirectory).ProviderPath
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$folderCheck = Join-Path $workingDirectory 'InstallFolderCheck.dll'
$customAction = Join-Path $workingDirectory 'InstallFolderCheck.CA.dll'
$dtf = $toolFiles['wixtoolset.dtf.windowsinstaller']
$sfx = Join-Path (Split-Path -Parent $toolFiles['wixtoolset.dtf.customaction']) 'x64\SfxCA.dll'
& $compiler /nologo /target:library /platform:x64 "/r:$dtf" "/out:$folderCheck" "$PSScriptRoot\installer\ValidateInstallFolder.cs" |
    ForEach-Object { Write-Host $_ }
if ($LASTEXITCODE -ne 0) { throw 'MSI folder check compilation failed.' }
& $toolFiles['wixtoolset.dtf.customaction'] $customAction $sfx $folderCheck "$PSScriptRoot\installer\CustomAction.config" $dtf |
    ForEach-Object { Write-Host $_ }
if ($LASTEXITCODE -ne 0) { throw 'MSI folder check packaging failed.' }

$licensePath = Join-Path $PSScriptRoot 'LICENSE'
$termsFile = Join-Path $workingDirectory 'License.rtf'
# Preserve paragraphs when reflowing the repository license into the dialog.
$paragraphs = ([IO.File]::ReadAllText($licensePath).Trim() -split '(?:\r?\n){2,}') | ForEach-Object {
    ($_ -replace '\r?\n', ' ').Replace('\', '\\').Replace('{', '\{').Replace('}', '\}')
}
$rtf = '{\rtf1\ansi\deff0{\fonttbl{\f0 Segoe UI;}}\f0\fs20 ' + ($paragraphs -join '\par\par ') + '}'
[IO.File]::WriteAllText($termsFile, $rtf, [Text.Encoding]::ASCII)

$fullOutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
[IO.Directory]::CreateDirectory($fullOutputDirectory) | Out-Null
$msiPath = Join-Path $fullOutputDirectory 'CodexDock-Windows-x64.msi'
$defines = @(
    '-d', "Version=$msiVersion",
    '-d', "BinaryDir=$binaryPath", '-d', "TermsFile=$termsFile",
    '-d', "LicensePath=$licensePath", '-d', "IconPath=$PSScriptRoot\assets\CodexDock.ico",
    '-d', "FolderCheck=$customAction"
)
$authoring = if ($ParentPickerFixture) { "$PSScriptRoot\tests\installer-014" } else { "$PSScriptRoot\installer" }
& dotnet --roll-forward Major $toolFiles['wix'] build -arch x64 -ext $toolFiles['wixtoolset.ui.wixext'] -ext $toolFiles['wixtoolset.netfx.wixext'] @defines -loc "$authoring\Setup.en-us.wxl" -pdbtype none -out $msiPath "$authoring\CodexDock.wxs" |
    ForEach-Object { Write-Host $_ }
if ($LASTEXITCODE -ne 0) { throw 'MSI build failed.' }

& "$PSScriptRoot\installer\Sign.ps1" -Path $msiPath | Out-Host
[pscustomobject]@{ Installer = $msiPath; Version = $msiVersion.ToString() }
