<#
.SYNOPSIS
Completes a Setup MSI the way "vpk pack" leaves it, so that it can take the place of an installed
older version.

.DESCRIPTION
An MSI that replaces a version lets that one uninstall itself first and then installs its own
files. As vpk packs it, four things go wrong with that:

- Windows Installer chooses the files to install while the older version is still there. It leaves
  out a file that the older version has with a higher version number, and then removes the older
  one together with the older version. The Setup of an earlier build of 2.0.0, run over 1.9.0,
  lost Microsoft.WinUI.dll that way, and the app did not start. REINSTALLMODE=amus makes
  Windows Installer install every file, whatever it finds.
- Uninstalling deletes %LOCALAPPDATA%\FluentTaskScheduler. Versions before 2.0 keep the settings
  and scripts there, and tasks created from those scripts run them from there for good. The
  helper, src/FluentTaskScheduler.SetupHelper, copies them to a safe place before the older
  version is removed and puts them back right after.
- Earlier builds of 2.0.0 do not let Windows Installer close them. While such an app runs in the
  notification area its files stay in use, and Windows wants to be restarted. The helper asks it
  to end first.
- Only a lower version number counts as older. A build that takes the place of another one with
  the same number would be installed next to that one, both in the same folder and each with an
  uninstaller of its own. Here the same number counts as older too.

And the dialog that asks whom to install for preselects "all users". With an installation for one
user present, that would put a second one next to it, so then it preselects "just for you".

The release workflow runs this on every MSI it packs. Changing an MSI needs Windows. The script
keeps to what Windows PowerShell 5.1 and PowerShell 7 both understand.

.EXAMPLE
dotnet build src/FluentTaskScheduler.SetupHelper -c Release -o helper
.\packaging\Complete-Setup.ps1 -Setup Releases\FluentTaskScheduler-win-x64.msi -Helper helper\FluentTaskScheduler.SetupHelper.exe
#>
[CmdletBinding()]
param(
    # The MSI. It is changed in place.
    [Parameter(Mandatory = $true)]
    [string] $Setup,

    # The built FluentTaskScheduler.SetupHelper.exe.
    [Parameter(Mandatory = $true)]
    [string] $Helper
)

$ErrorActionPreference = 'Stop'
$Setup = (Resolve-Path -LiteralPath $Setup).ProviderPath
$Helper = (Resolve-Path -LiteralPath $Helper).ProviderPath

# Windows PowerShell does not see the members of Windows Installer's objects, so they are called
# by name.
function Invoke-Member($Object, [string] $Name, [System.Reflection.BindingFlags] $Kind, [object[]] $Arguments) {
    $Object.GetType().InvokeMember($Name, $Kind, $null, $Object, $Arguments)
}

# Runs one statement. A "?" in it stands for the next of the values: a text, a number, or a file
# whose content goes into the database. Returns the first column of the first row, if there is one.
function Invoke-Sql([string] $Sql, [object[]] $Values = @()) {
    $view = Invoke-Member $database 'OpenView' 'InvokeMethod' @($Sql)
    $record = Invoke-Member $windowsInstaller 'CreateRecord' 'InvokeMethod' @($Values.Count)
    for ($i = 1; $i -le $Values.Count; $i++) {
        $value = $Values[$i - 1]
        if ($value -is [System.IO.FileInfo]) { Invoke-Member $record 'SetStream' 'InvokeMethod' @($i, $value.FullName) | Out-Null }
        elseif ($value -is [int]) { Invoke-Member $record 'IntegerData' 'SetProperty' @($i, $value) | Out-Null }
        else { Invoke-Member $record 'StringData' 'SetProperty' @($i, $value) | Out-Null }
    }
    Invoke-Member $view 'Execute' 'InvokeMethod' @($record) | Out-Null
    if ($Sql -like 'SELECT *') {
        $row = Invoke-Member $view 'Fetch' 'InvokeMethod' $null
        if ($row) { Invoke-Member $row 'StringData' 'GetProperty' @(1) }
    }
    Invoke-Member $view 'Close' 'InvokeMethod' $null | Out-Null
}

function Get-Sequence([string] $Table, [string] $Action) {
    $number = Invoke-Sql "SELECT ``Sequence`` FROM ``$Table`` WHERE ``Action`` = '$Action'"
    if (-not $number) { throw "$Setup has no $Action in $Table, so vpk packs it differently now." }
    [int] $number
}

function Add-Action([string] $Name, [int] $Type, [string] $Source, [string] $Target) {
    Invoke-Sql 'INSERT INTO `CustomAction` (`Action`, `Type`, `Source`, `Target`) VALUES (?, ?, ?, ?)' @($Name, $Type, $Source, $Target)
}

function Add-ToSequence([string] $Table, [string] $Action, [string] $Condition, [int] $Number) {
    Invoke-Sql "INSERT INTO ``$Table`` (``Action``, ``Condition``, ``Sequence``) VALUES (?, ?, ?)" @($Action, $Condition, $Number)
}

$windowsInstaller = New-Object -ComObject WindowsInstaller.Installer
$readAndChange = 1
$database = Invoke-Member $windowsInstaller 'OpenDatabase' 'InvokeMethod' @($Setup, $readAndChange)

# The version that is searched for ends below this one. The columns are the key of the table and
# cannot be changed, so the row makes way for one that ends with this version.
$olderVersionFound = 'WIX_UPGRADE_DETECTED'
$row = "``Upgrade`` WHERE ``ActionProperty`` = '$olderVersionFound'"
$upgradeCode = Invoke-Sql "SELECT ``UpgradeCode`` FROM $row"
$thisVersion = Invoke-Sql "SELECT ``VersionMax`` FROM $row"
$language = Invoke-Sql "SELECT ``Language`` FROM $row"
if (-not $upgradeCode -or -not $thisVersion) { throw "$Setup looks for older versions in another way than this script knows." }
$migrateFeatures = 1     # msidbUpgradeAttributesMigrateFeatures, which the row had
$includeMaximum = 512    # msidbUpgradeAttributesVersionMaxInclusive
Invoke-Sql "DELETE FROM $row"
Invoke-Sql 'INSERT INTO `Upgrade` (`UpgradeCode`, `VersionMax`, `Language`, `Attributes`, `ActionProperty`) VALUES (?, ?, ?, ?, ?)' @(
    $upgradeCode, $thisVersion, $language, ($migrateFeatures + $includeMaximum), $olderVersionFound)

# Every file is installed, whatever is there; registry values and shortcuts as by default.
Invoke-Sql 'INSERT INTO `Property` (`Property`, `Value`) VALUES (?, ?)' @('REINSTALLMODE', 'amus')

# The helper runs as the user who installs, whose app and whose files these are. It ends the app
# before InstallValidate, which looks for programs that use the files. The files it carries over
# right before and right after the removal, before the new version changes anything.
$validate = Get-Sequence 'InstallExecuteSequence' 'InstallValidate'
$remove = Get-Sequence 'InstallExecuteSequence' 'RemoveExistingProducts'
$initialize = Get-Sequence 'InstallExecuteSequence' 'InstallInitialize'
if (-not ($validate -lt $remove -and $remove -lt $initialize -and $initialize - $validate -gt 3)) {
    throw "$Setup removes the older version at another point ($validate, $remove, $initialize) than this script knows."
}

$helperName = 'SetupHelper'
$folder = '"[LocalAppDataFolder]FluentTaskScheduler"'
$safePlace = '"[LocalAppDataFolder]TRGamer-tech\KeptBySetup"'
$runProgram = 2          # msidbCustomActionTypeExe, stored in the MSI: a failure ends the installation
$carryOnAnyway = 64      # msidbCustomActionTypeContinue: a failure does not

Invoke-Sql 'INSERT INTO `Binary` (`Name`, `Data`) VALUES (?, ?)' @($helperName, (Get-Item -LiteralPath $Helper))
Add-Action 'EndRunningApp' ($runProgram + $carryOnAnyway) $helperName 'end FluentTaskScheduler'
Add-Action 'KeepUserFiles' $runProgram $helperName "keep $folder $safePlace"
# The older version is gone by then, so ending the installation would take the app from the user as
# well. A file that could not be brought back stays in the safe place.
Add-Action 'PutUserFilesBack' ($runProgram + $carryOnAnyway) $helperName "put-back $safePlace $folder"
Invoke-Sql "UPDATE ``InstallExecuteSequence`` SET ``Sequence`` = $($validate + 2) WHERE ``Action`` = 'RemoveExistingProducts'"
Add-ToSequence 'InstallExecuteSequence' 'EndRunningApp' $olderVersionFound ($validate - 1)
Add-ToSequence 'InstallExecuteSequence' 'KeepUserFiles' $olderVersionFound ($validate + 1)
# Not only after a removal: whenever a Setup runs, it brings back what an earlier one had to leave.
Add-ToSequence 'InstallExecuteSequence' 'PutUserFilesBack' 'NOT REMOVE' ($validate + 3)

# Before the dialogs open, Windows Installer looks for older versions of this user alone.
$setProperty = 51        # msidbCustomActionTypeTextData + msidbCustomActionTypeProperty
$find = Get-Sequence 'InstallUISequence' 'FindRelatedProducts'
Add-Action 'PreselectJustForYou' $setProperty 'WixAppFolder' 'WixPerUserFolder'
Add-ToSequence 'InstallUISequence' 'PreselectJustForYou' $olderVersionFound ($find + 1)

Invoke-Member $database 'Commit' 'InvokeMethod' $null | Out-Null

# The database keeps the file open for as long as it lives.
[System.Runtime.InteropServices.Marshal]::FinalReleaseComObject($database) | Out-Null
[System.Runtime.InteropServices.Marshal]::FinalReleaseComObject($windowsInstaller) | Out-Null
[GC]::Collect()
[GC]::WaitForPendingFinalizers()

"$(Split-Path $Setup -Leaf) installs every file and carries the user's files over the removal of an older version."
