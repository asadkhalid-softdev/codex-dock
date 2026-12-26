param(
    [Parameter(Mandatory)]
    [string]$Installer,
    [string]$PreviousInstaller,
    [string]$RebuiltInstaller,
    [string]$Setup,
    [string]$ParentPickerInstaller
)
$ErrorActionPreference = 'Stop'
$packagePath = (Resolve-Path -LiteralPath $Installer).ProviderPath
$windowsInstaller = New-Object -ComObject WindowsInstaller.Installer

function Get-MsiRows($PackagePath, $Query, $ColumnCount = 1) {
    $database = $windowsInstaller.GetType().InvokeMember('OpenDatabase', 'InvokeMethod', $null, $windowsInstaller, @($PackagePath, 0))
    $view = $database.GetType().InvokeMember('OpenView', 'InvokeMethod', $null, $database, @($Query))
    try {
        $null = $view.GetType().InvokeMember('Execute', 'InvokeMethod', $null, $view, $null)
        while ($record = $view.GetType().InvokeMember('Fetch', 'InvokeMethod', $null, $view, $null)) {
            $columns = foreach ($column in (1..$ColumnCount)) {
                $record.GetType().InvokeMember('StringData', 'GetProperty', $null, $record, @($column))
            }
            $columns -join '|'
        }
    } finally {
        $null = $view.GetType().InvokeMember('Close', 'InvokeMethod', $null, $view, $null)
    }
}

$dialogs = Get-MsiRows $packagePath 'SELECT `Dialog` FROM `Dialog`'
foreach ($dialog in @('LicenseAgreementDlg', 'BrowseDlg', 'InstallDirDlg', 'MaintenanceTypeDlg', 'MsiRMFilesInUse')) {
    if ($dialog -notin $dialogs) { throw "Missing MSI dialog $dialog." }
}
$maintenanceCondition = Get-MsiRows $packagePath ('SELECT `Condition` FROM `InstallUISequence` WHERE `Action` = ' + "'MaintenanceWelcomeDlg'")
if ($maintenanceCondition -notmatch '^Installed\b') {
    throw 'Rerunning the installed package must open the maintenance wizard.'
}
$uiControls = Get-MsiRows $packagePath 'SELECT `Dialog_`, `Control`, `Type`, `Property` FROM `Control`' 4
if ('LicenseAgreementDlg|LicenseAcceptedCheckBox|CheckBox|LicenseAccepted' -notin $uiControls) {
    throw 'MSI lacks the license acceptance checkbox.'
}
$conditions = Get-MsiRows $packagePath 'SELECT `Dialog_`, `Control_`, `Action`, `Condition` FROM `ControlCondition`' 4
if ('LicenseAgreementDlg|Next|Disable|LicenseAccepted <> "1"' -notin $conditions) {
    throw 'MSI must require acceptance before advancing from the license.'
}
$license = Get-MsiRows $packagePath ('SELECT `Text` FROM `Control` WHERE `Control` = ' + "'LicenseText'")
if ($license -notmatch 'MIT License.+THE SOFTWARE IS PROVIDED "AS IS"') {
    throw 'The MIT License was not embedded.'
}
$files = Get-MsiRows $packagePath 'SELECT `FileName` FROM `File`' | ForEach-Object { ($_ -split '\|')[-1] }
if (Compare-Object @('CodexDock.exe', 'CodexDock.exe.config', 'DockCleanup.exe', 'LICENSE') @($files)) {
    throw 'Unexpected installer payload.'
}
$properties = Get-MsiRows $packagePath 'SELECT `Property`, `Value` FROM `Property`' 2
if ('ALLUSERS|1' -notin $properties -or 'WIXUI_INSTALLDIR|INSTALLFOLDER' -notin $properties) {
    throw 'MSI must allow a machine-wide install in a chosen location.'
}
$folder = Get-MsiRows $packagePath 'SELECT `Directory`, `Directory_Parent`, `DefaultDir` FROM `Directory`' 3
if (!($folder -match '^INSTALLFOLDER\|ProgramFiles64Folder\|(?:[^|]+\|)?CodexDock$')) {
    throw 'MSI must default to Program Files\CodexDock and use the exact chosen folder.'
}
$folderPermission = Get-MsiRows $packagePath 'SELECT `Table`, `SDDLText` FROM `MsiLockPermissionsEx`' 2
if ($folderPermission -notmatch '^CreateFolder\|D:P') {
    throw 'MSI must protect the machine-wide program folder.'
}
$shortcutRows = Get-MsiRows $packagePath 'SELECT `Directory_`, `Target`, `ShowCmd` FROM `Shortcut`' 3
if (Compare-Object @('ProgramMenuFolder|[#DockExe]|3', 'DesktopFolder|[#DockExe]|3') @($shortcutRows)) {
    throw 'MSI shortcuts are missing or incorrectly configured.'
}
Write-Host 'Verified the MSI license, location and maintenance dialogs, payload, and shortcuts.'
if (!$PreviousInstaller -and !$RebuiltInstaller -and !$Setup -and !$ParentPickerInstaller) { return }
if (!$PreviousInstaller -or !$RebuiltInstaller -or !$Setup -or !$ParentPickerInstaller) {
    throw 'Supply the setup EXE and comparison installers for the lifecycle checks.'
}

# The live installation checks run only in a clean, disposable Windows user profile.
if (!$env:RUNNER_TEMP) { throw 'MSI lifecycle tests require a disposable Windows runner.' }
$registry = 'HKLM:\Software\Codex Dock\Installer'
$legacyRegistry = 'HKCU:\Software\Codex Dock\Installer'
$startShortcut = Join-Path ([Environment]::GetFolderPath('CommonPrograms')) 'Codex Dock.lnk'
$desktopShortcut = Join-Path ([Environment]::GetFolderPath('CommonDesktopDirectory')) 'Codex Dock.lnk'
$dataDirectory = Join-Path $env:LOCALAPPDATA 'CodexDock'
$programFiles = [Environment]::GetFolderPath('ProgramFiles')
$defaultLocation = Join-Path $programFiles 'CodexDock'
foreach ($path in @($registry, $legacyRegistry, $startShortcut, $desktopShortcut, $dataDirectory, $defaultLocation)) {
    if (Test-Path -LiteralPath $path) { throw "MSI lifecycle test requires a clean profile. Found $path." }
}
$previousPath = (Resolve-Path -LiteralPath $PreviousInstaller).ProviderPath
$rebuiltPath = (Resolve-Path -LiteralPath $RebuiltInstaller).ProviderPath
$productQuery = 'SELECT `Value` FROM `Property` WHERE `Property` = ' + "'ProductCode'"
$versionQuery = 'SELECT `Value` FROM `Property` WHERE `Property` = ' + "'ProductVersion'"
$oldCode = Get-MsiRows $previousPath $productQuery
$newCode = Get-MsiRows $packagePath $productQuery
$rebuiltCode = Get-MsiRows $rebuiltPath $productQuery
$olderVersion = [version](Get-MsiRows $previousPath $versionQuery)
$currentVersion = [version](Get-MsiRows $packagePath $versionQuery)
$rebuiltVersion = [version](Get-MsiRows $rebuiltPath $versionQuery)
if ($olderVersion -ge $currentVersion -or $currentVersion -ne $rebuiltVersion -or
    @(@($oldCode, $newCode, $rebuiltCode) | Select-Object -Unique).Count -ne 3) {
    throw 'Expected an older installer and two builds of the current version with distinct product codes.'
}
$testDir = Join-Path $env:RUNNER_TEMP ('codex-dock-msi-test-' + [guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($testDir) | Out-Null
$installLocation = Join-Path $testDir 'Dock Test'
$installedExe = Join-Path $installLocation 'CodexDock.exe'
$installedConfig = Join-Path $installLocation 'CodexDock.exe.config'

function Invoke-Msi($Action, $Target, $Name, $ExpectedExitCode = 0, $Properties = '') {
    Write-Host "Testing MSI $Name."
    $log = Join-Path $testDir "$Name.log"
    $arguments = "$Action `"$Target`" /qn /norestart /l*v `"$log`" $Properties"
    $result = Start-Process msiexec.exe -ArgumentList $arguments -WindowStyle Hidden -Wait -PassThru
    if ($result.ExitCode -ne $ExpectedExitCode) {
        $diagnostics = Select-String -LiteralPath $log -Pattern 'SFXCA|CustomAction|Install folder|Return value 3|Error \d{4}'
        $diagnostics | Select-Object -Last 35 | ForEach-Object { Write-Host $_.Line }
        throw "MSI $Name exited $($result.ExitCode), expected $ExpectedExitCode."
    }
    if (Select-String -LiteralPath $log -Pattern 'Error 1926|Note: 1: 1926' -Quiet) {
        throw "MSI $Name logged a rollback permissions warning."
    }
}

function Get-ProductState($ProductCode) {
    $windowsInstaller.GetType().InvokeMember('ProductState', 'GetProperty', $null, $windowsInstaller, @($ProductCode))
}

function Assert-CustomLocation {
    if (!(Test-Path -LiteralPath $installedExe) -or
        (Get-ItemPropertyValue -LiteralPath $registry -Name 'InstallLocation').TrimEnd('\') -ne $installLocation) {
        throw 'MSI lost the custom installation path.'
    }
    if (!(Get-Acl -LiteralPath $installLocation).AreAccessRulesProtected) {
        throw 'Machine-wide program files must use a protected folder ACL.'
    }
    $shell = New-Object -ComObject WScript.Shell
    foreach ($link in @($startShortcut, $desktopShortcut)) {
        if (!(Test-Path -LiteralPath $link) -or $shell.CreateShortcut($link).TargetPath -ne $installedExe) {
            throw "MSI did not create the expected shortcut at $link."
        }
    }
}

$sentinel = Join-Path $dataDirectory 'installer-test-profile'
[IO.Directory]::CreateDirectory($dataDirectory) | Out-Null
[IO.File]::WriteAllText($sentinel, 'user data')

New-Item -Path $legacyRegistry -Force | Out-Null
try {
    New-ItemProperty -LiteralPath $legacyRegistry -Name 'InstallLocation' -Value $defaultLocation | Out-Null
    Invoke-Msi '/i' $packagePath 'legacy scope guard' -ExpectedExitCode 1603
    if (!(Select-String -LiteralPath (Join-Path $testDir 'legacy scope guard.log') -SimpleMatch 'Uninstall the earlier per-user Codex Dock')) {
        throw 'The installer did not detect the per-user installation marker.'
    }
} finally {
    Remove-Item -LiteralPath $legacyRegistry
}

$setupPath = (Resolve-Path -LiteralPath $Setup).ProviderPath
Invoke-Msi '/i' $packagePath 'standalone MSI default install'
Invoke-Msi '/x' $newCode 'remove standalone default install'
Write-Host 'Testing setup EXE install and rerun.'
foreach ($attempt in 1..2) {
    $process = Start-Process -FilePath $setupPath -ArgumentList '/quiet' -WindowStyle Hidden -Wait -PassThru
    if ($process.ExitCode -ne 0 -or (Get-ProductState $newCode) -ne 5) {
        throw "Setup EXE attempt $attempt failed with exit code $($process.ExitCode)."
    }
}
if (!(Test-Path -LiteralPath (Join-Path $defaultLocation 'CodexDock.exe'))) {
    throw 'Setup EXE did not install into Program Files by default.'
}
$defaultConfig = Join-Path $defaultLocation 'CodexDock.exe.config'
Remove-Item -LiteralPath $defaultConfig
Invoke-Msi '/fomus' $newCode 'repair from cached EXE payload'
if (!(Test-Path -LiteralPath $defaultConfig)) { throw 'Setup cache did not supply the repair files.' }
Invoke-Msi '/x' $newCode 'remove EXE install'

$occupied = Join-Path $testDir 'Unrelated folder'
[IO.Directory]::CreateDirectory($occupied) | Out-Null
$keep = Join-Path $occupied 'keep.txt'
[IO.File]::WriteAllText($keep, 'unrelated data')
Invoke-Msi '/i' $packagePath 'occupied folder guard' -ExpectedExitCode 1603 -Properties "INSTALLFOLDER=`"$occupied`""
if (!(Select-String -LiteralPath (Join-Path $testDir 'occupied folder guard.log') -SimpleMatch 'Install folder rejected: Choose an empty program folder') -or
    [IO.File]::ReadAllText($keep) -ne 'unrelated data' -or
    (Test-Path -LiteralPath (Join-Path $occupied 'CodexDock.exe'))) {
    throw 'Setup must preserve an unrelated existing folder.'
}

$parentPickerPath = (Resolve-Path -LiteralPath $ParentPickerInstaller).ProviderPath
$parentPickerCode = Get-MsiRows $parentPickerPath $productQuery
$pastedPath = Join-Path $testDir 'CodexDock'
$nestedExe = Join-Path $pastedPath 'CodexDock\CodexDock.exe'
Invoke-Msi '/i' $parentPickerPath 'install parent-picker preview' -Properties "INSTALLROOT=`"$pastedPath`""
if (!(Test-Path -LiteralPath $nestedExe)) { throw 'Expected the old MSI to append a CodexDock folder.' }
Invoke-Msi '/i' $packagePath 'move nested installation to exact path' -Properties "INSTALLFOLDER=`"$pastedPath`""
if (!(Test-Path -LiteralPath (Join-Path $pastedPath 'CodexDock.exe')) -or
    (Test-Path -LiteralPath $nestedExe) -or
    (Get-ItemPropertyValue -LiteralPath $registry -Name 'InstallLocation').TrimEnd('\') -ne $pastedPath -or
    (Get-ProductState $parentPickerCode) -eq 5) {
    throw 'Setup must move the nested installation to the exact chosen path.'
}
Invoke-Msi '/x' $newCode 'remove relocated install'

Invoke-Msi '/i' $previousPath 'install' -Properties "INSTALLFOLDER=`"$installLocation`""
Assert-CustomLocation
if ((Get-ProductState $oldCode) -ne 5) { throw 'Windows Installer did not register the initial product.' }

Invoke-Msi '/i' $packagePath 'upgrade'
Assert-CustomLocation
if ((Get-ProductState $newCode) -ne 5 -or (Get-ProductState $oldCode) -eq 5) {
    throw 'Upgrade failed to replace the old product registration.'
}

Invoke-Msi '/i' $packagePath 'rerun'
Assert-CustomLocation

Remove-Item -LiteralPath $installedConfig
Invoke-Msi '/fomus' $packagePath 'repair'
Assert-CustomLocation
if (!(Test-Path -LiteralPath $installedConfig)) { throw 'Repair failed to restore the missing configuration.' }

Invoke-Msi '/i' $rebuiltPath 'same-version replacement'
Assert-CustomLocation
if ((Get-ProductState $rebuiltCode) -ne 5 -or (Get-ProductState $newCode) -eq 5) {
    throw 'The rebuilt MSI failed to replace the first MSI of the same version.'
}
Invoke-Msi '/i' $rebuiltPath 'rerun after same-version replacement'
Assert-CustomLocation

Invoke-Msi '/i' $previousPath 'downgrade' -ExpectedExitCode 1603
if (!(Select-String -LiteralPath (Join-Path $testDir 'downgrade.log') -SimpleMatch 'A newer version of Codex Dock is already installed.')) {
    throw 'The earlier MSI failed for a reason other than the downgrade guard.'
}
Assert-CustomLocation

Invoke-Msi '/x' $rebuiltCode 'uninstall'
foreach ($path in @($installedExe, $installedConfig, $startShortcut, $desktopShortcut)) {
    if (Test-Path -LiteralPath $path) { throw "Uninstall left the installed file $path." }
}
if ((Get-ProductState $rebuiltCode) -eq 5 -or [IO.File]::ReadAllText($sentinel) -ne 'user data') {
    throw 'Uninstall must unregister the product and preserve user data.'
}
Write-Host 'Verified installation, reruns, repair, upgrades, same-version replacement, downgrade prevention, and uninstall with data preservation.'
