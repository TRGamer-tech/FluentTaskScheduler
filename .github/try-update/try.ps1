# Temporary: replaces an installed version with another one on a fresh machine, one way per run.
param([string] $Arch, [string] $Way, [string] $Drive, [string] $Helper, [string] $Own)
$ErrorActionPreference = 'Stop'

$machineFolder = "$env:ProgramFiles\FluentTaskScheduler"
$userFolder = "$env:LOCALAPPDATA\FluentTaskScheduler"
$newData = "$env:LOCALAPPDATA\TRGamer-tech\FluentTaskScheduler"
$begun = Get-Date

function Get-Setup([string] $version, [string] $hash) {
  $file = "$env:RUNNER_TEMP\Setup-$version.msi"
  if (-not (Test-Path $file)) {
    Invoke-WebRequest "https://github.com/TRGamer-tech/FluentTaskScheduler/releases/download/V$version/Setup-$Arch.msi" -OutFile $file -MaximumRetryCount 3 -RetryIntervalSec 5
  }
  $found = (Get-FileHash $file -Algorithm SHA256).Hash
  if ($hash -and $found -ne $hash) { throw "Setup-$Arch.msi of $version has the SHA-256 $found." }
  $file
}
function Get-Old { Get-Setup '1.9.0' @{ x64 = 'AFAD2A1E61E4B3F87C1EE2B7ED4E55CFAC9B13DBC5AF7CA99745DA4977539362' }[$Arch] }
function Get-Published { Get-Setup '2.0.0' @{ x64 = '289CEF18D62CC7560E8B8FCCE343147513C61F8EA13F9A8789DB89606D0B839D'; arm64 = '20A45D3E0981BB27D3582CEE6260746F479BD4872F54DCB7B412366460DDD142' }[$Arch] }

# The published 2.0.0 as the 2.0.1 that the release workflow would make of it: another number and
# product code, completed by the script that is to be tried.
function Get-Completed {
  $msi = "$env:RUNNER_TEMP\Setup-2.0.1.msi"
  if (Test-Path $msi) { return $msi }
  Copy-Item (Get-Published) $msi
  function Call($object, $name, $kind, $arguments) { $object.GetType().InvokeMember($name, [System.Reflection.BindingFlags] $kind, $null, $object, $arguments) }
  $installer = New-Object -ComObject WindowsInstaller.Installer
  $database = Call $installer 'OpenDatabase' 'InvokeMethod' @($msi, 1)
  foreach ($sql in "UPDATE ``Property`` SET ``Value`` = '2.0.1.0' WHERE ``Property`` = 'ProductVersion'",
                   "UPDATE ``Property`` SET ``Value`` = '$([guid]::NewGuid().ToString('B').ToUpperInvariant())' WHERE ``Property`` = 'ProductCode'",
                   "UPDATE ``Registry`` SET ``Value`` = '2.0.1' WHERE ``Name`` = 'DisplayVersion'",
                   'DELETE FROM `Upgrade`',
                   "INSERT INTO ``Upgrade`` (``UpgradeCode``, ``VersionMax``, ``Language``, ``Attributes``, ``ActionProperty``) VALUES ('{33487A7D-7536-5BBC-B401-C44E47A39EC1}', '2.0.1.0', '1033', 1, 'WIX_UPGRADE_DETECTED')",
                   "INSERT INTO ``Upgrade`` (``UpgradeCode``, ``VersionMin``, ``Language``, ``Attributes``, ``ActionProperty``) VALUES ('{33487A7D-7536-5BBC-B401-C44E47A39EC1}', '2.0.1.0', '1033', 2, 'WIX_DOWNGRADE_DETECTED')") {
    $view = Call $database 'OpenView' 'InvokeMethod' @($sql)
    Call $view 'Execute' 'InvokeMethod' $null | Out-Null
    Call $view 'Close' 'InvokeMethod' $null | Out-Null
  }
  $summary = Call $database 'SummaryInformation' 'GetProperty' @(1)
  Call $summary 'Property' 'SetProperty' @(9, [guid]::NewGuid().ToString('B').ToUpperInvariant()) | Out-Null
  Call $summary 'Persist' 'InvokeMethod' $null | Out-Null
  Call $database 'Commit' 'InvokeMethod' $null | Out-Null
  $summary, $view, $database, $installer | ForEach-Object { [System.Runtime.InteropServices.Marshal]::FinalReleaseComObject($_) | Out-Null }
  [GC]::Collect(); [GC]::WaitForPendingFinalizers()
  & "$PSScriptRoot\..\..\packaging\Complete-Setup.ps1" -Setup $msi -Helper $Helper | Write-Host
  $msi
}

function Install([string] $msi, [string] $for, [string] $log) {
  $properties = switch ($for) {
    'everyone'     { 'ALLUSERS=1', 'MSIINSTALLPERUSER=""' }
    'everyone-old' { 'ALLUSERS=1', 'MSIINSTALLPERUSER=""', "INSTALLFOLDER=`"$machineFolder`"" }
    'just-me-old'  { , "INSTALLFOLDER=`"$userFolder`"" }
    default        { }
  }
  $run = Start-Process msiexec.exe -ArgumentList (@('/i', "`"$msi`"", '/qn', '/norestart', '/l*v', "`"$env:TRY_PICTURES\$log.log`"") + $properties) -Wait -PassThru
  "installed $(Split-Path $msi -Leaf) $properties -> exit code $($run.ExitCode)"
}

function Get-Installed {
  @($machineFolder, $userFolder) + @(Get-PSDrive -PSProvider FileSystem | ForEach-Object { "$($_.Root)FluentTaskScheduler" }) |
    Where-Object { Test-Path "$_\current\FluentTaskScheduler.exe" }
}

function Show-State([string] $when) {
  ''
  "=== $when"
  foreach ($root in @(@(Get-Installed) + $machineFolder, $userFolder, $newData, (Split-Path $newData)) | Select-Object -Unique) {
    if (-not (Test-Path $root)) { "  ${root}: not there"; continue }
    "  ${root}: $((Get-ChildItem $root -Force | ForEach-Object { if ($_.PSIsContainer) { "$($_.Name)\" } else { $_.Name } }) -join ', ')"
    if (Test-Path "$root\current\FluentTaskScheduler.exe") {
      "      app: $((Get-Item "$root\current\FluentTaskScheduler.exe").VersionInfo.ProductVersion), $(@(Get-ChildItem "$root\current" -Recurse -File).Count) files, missing: $(('Microsoft.WinUI.dll', 'Microsoft.InteractiveExperiences.Projection.dll' | Where-Object { -not (Test-Path "$root\current\$_") }) -join ', ')"
    }
    if (Test-Path "$root\settings.json") { "      settings: reminder time $((Get-Content "$root\settings.json" -Raw | ConvertFrom-Json).ReminderLeadMinutes)" }
    if (Test-Path "$root\Scripts") { "      scripts: $((Get-ChildItem "$root\Scripts").Name -join ', ')" }
  }
  foreach ($hive in 'HKLM:', 'HKCU:') {
    Get-ItemProperty "$hive\Software\Microsoft\Windows\CurrentVersion\Uninstall\*" -ErrorAction SilentlyContinue |
      Where-Object { $_.DisplayName -like '*FluentTaskScheduler*' } |
      ForEach-Object { "  listed in $hive $($_.PSChildName): version $($_.DisplayVersion)$(if ($_.SystemComponent) { ', hidden' }), $($_.InstallLocation)" }
  }
  Get-Process FluentTaskScheduler, Update -ErrorAction SilentlyContinue | ForEach-Object { "  running: $($_.Id) $($_.Path)" }
}

function Stop-App { Get-Process FluentTaskScheduler -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep 2 }

function Add-UserFiles {
  New-Item -ItemType Directory -Force "$userFolder\Scripts", "$userFolder\ExecutionHistory" | Out-Null
  Set-Content "$userFolder\settings.json" '{ "Theme": "Dark", "ReminderLeadMinutes": 17, "HasCompletedOnboarding": true, "LastSeenVersion": "V2.0.0" }'
  Set-Content "$userFolder\Scripts\Saved with 1.9.0.ps1" "Write-Output 'Saved with 1.9.0'"
  Set-Content "$userFolder\ExecutionHistory\kept.txt" 'x'
}

function Start-Old([string] $folder) {
  & $Drive start standard "$folder\FluentTaskScheduler.exe"
  Start-Sleep 12
  & $Drive look 'with-the-old-version'
}

function Get-MsiLines([string] $log, [string] $pattern) {
  Select-String -Path "$env:TRY_PICTURES\$log.log" -Pattern $pattern | Select-Object -First 24 -ExpandProperty Line | ForEach-Object { "      msi: $($_.Substring(0, [Math]::Min(230, $_.Length)))" }
}
$interesting = 'Disallowing installation|Doing action: (KeepUserFiles|RemoveExistingProducts|PutUserFilesBack|PreselectJustForYou)|(KeepUserFiles|PutUserFilesBack).*(error|Return value)|Error 17|Product: .* -- |WIX_UPGRADE_DETECTED property|MainEngineThread is returning'

''
"=== $Way ($Arch)"
$log = 'install-new'
switch ($Way) {
  # The published Setup of 2.0.0: where does it work, and where not?
  'published-on-a-clean-machine-everyone' { Install (Get-Published) 'everyone' $log }
  'published-on-a-clean-machine-just-me'  { Install (Get-Published) '' $log }
  'published-over-just-me' {
    Install (Get-Old) 'just-me-old' 'install-1.9.0'; Add-UserFiles; Show-State 'with 1.9.0'
    Install (Get-Published) '' $log
  }
  'published-over-silent' {
    Install (Get-Old) '' 'install-1.9.0'; Add-UserFiles; Show-State 'with 1.9.0'
    Install (Get-Published) '' $log
  }
  # The completed one, over 1.9.0 that is running, as it does in the notification area.
  'completed-over-everyone' {
    Install (Get-Old) 'everyone-old' 'install-1.9.0'; Add-UserFiles; Start-Old $machineFolder; Show-State 'with 1.9.0'
    Install (Get-Completed) 'everyone' $log
  }
  'completed-over-just-me' {
    Install (Get-Old) 'just-me-old' 'install-1.9.0'; Add-UserFiles; Start-Old $userFolder; Show-State 'with 1.9.0'
    Install (Get-Completed) '' $log
  }
  'completed-over-silent' {
    Install (Get-Old) '' 'install-1.9.0'; Add-UserFiles; Show-State 'with 1.9.0'
    Install (Get-Completed) '' $log
  }
  'completed-over-the-broken-one' {
    Install (Get-Old) 'everyone-old' 'install-1.9.0'
    Install (Get-Published) 'everyone' 'install-2.0.0'; Add-UserFiles; Show-State 'with the published 2.0.0 over 1.9.0'
    Install (Get-Completed) 'everyone' $log
  }
  'completed-over-an-updated-one' {
    Install (Get-Old) 'just-me-old' 'install-1.9.0'; Add-UserFiles
    & $Drive start standard "$userFolder\FluentTaskScheduler.exe"
    & $Drive wait 150 'prompt'
    & $Drive press PrimaryButton
    Start-Sleep 40
    Show-State 'with 1.9.0, updated to 2.0.0 from inside the app'
    Install (Get-Completed) '' $log
  }
  'completed-dialogs-over-everyone' {
    Install (Get-Old) 'everyone-old' 'install-1.9.0'; Add-UserFiles; Start-Old $machineFolder; Show-State 'with 1.9.0'
    & $Drive setup (Get-Completed) $log
    Start-Sleep 8
    & $Drive look 'after-the-setup'
  }
  'completed-dialogs-over-just-me' {
    Install (Get-Old) 'just-me-old' 'install-1.9.0'; Add-UserFiles; Show-State 'with 1.9.0'
    & $Drive setup (Get-Completed) $log
    Start-Sleep 8
    & $Drive look 'after-the-setup'
  }
  'completed-dialogs-over-just-me-for-all-users' {
    Install (Get-Old) 'just-me-old' 'install-1.9.0'; Add-UserFiles; Show-State 'with 1.9.0'
    & $Drive setup (Get-Completed) $log 'all users'
    Start-Sleep 8
    & $Drive look 'after-the-setup'
  }
  # The app of this branch, packed as 1.9.5: finds the published 2.0.0 without administrator rights.
  'update-for-everyone' {
    Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System' | Select-Object EnableLUA, ConsentPromptBehaviorAdmin, PromptOnSecureDesktop, FilterAdministratorToken | Format-List
    Install $Own 'everyone' $log; Add-UserFiles
    & $Drive start standard "$machineFolder\FluentTaskScheduler.exe"
    & $Drive wait 150 'prompt'
    Show-State 'with the prompt open'
    & $Drive press PrimaryButton
    foreach ($second in 3, 6, 12) { Start-Sleep $second; "--- $second seconds more"; & $Drive look "after-restart-now-$second" 'Update'; Get-Process FluentTaskScheduler, Update -ErrorAction SilentlyContinue | ForEach-Object { "  running: $($_.Id) $($_.Path)" } }
    & $Drive answer 'Update' 'after-the-answer'
    Start-Sleep 30
    & $Drive look 'thirty-seconds-later' 'Update'
    & $Drive look 'thirty-seconds-later-the-app'
  }
}
Get-MsiLines $log $interesting
Show-State 'afterwards'

# --- does it start without administrator rights, and where are the user's files then?
foreach ($folder in Get-Installed) {
  Stop-App
  ''
  "=== the app in $folder, started without administrator rights"
  & $Drive start standard "$folder\FluentTaskScheduler.exe"
  Start-Sleep 10
  & $Drive look "started-$((Split-Path $folder -Parent) -replace '\W', '')"
}
Show-State 'after that start'
Stop-App

''
'=== what Windows noted'
Get-WinEvent -FilterHashtable @{ LogName = 'Application'; Level = 1, 2; StartTime = $begun } -ErrorAction SilentlyContinue |
  Where-Object { $_.Message -like '*FluentTaskScheduler*' } | Select-Object -First 4 |
  ForEach-Object { "--- $($_.TimeCreated) $($_.ProviderName) $($_.Id)"; ($_.Message -split "`n" | Select-Object -First 14) -join "`n" }
if ($Way -eq 'update-for-everyone') {
  Get-Item "$machineFolder\velopack.log", "$env:LOCALAPPDATA\velopack\*.log", "$env:TEMP\velopack*.log", "$newData\*Log*.txt" -ErrorAction SilentlyContinue |
    ForEach-Object { "--- $($_.FullName)"; Get-Content $_.FullName -Tail 120 }
}
exit 0
