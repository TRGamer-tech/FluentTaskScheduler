# Temporary: ends the app in the middle of its start, sixty times, and counts how it ended.
param([string] $Exe)
$ErrorActionPreference = 'Stop'
$request = "FluentTaskScheduler_$([System.Security.Principal.WindowsIdentity]::GetCurrent().User.Value)_Exit"
$codes = foreach ($start in 1..60) {
  $env:FLUENTTASKSCHEDULER_DATA = "$env:RUNNER_TEMP\data-$start"
  New-Item -ItemType Directory $env:FLUENTTASKSCHEDULER_DATA | Out-Null
  Set-Content "$env:FLUENTTASKSCHEDULER_DATA\settings.json" '{ "HasCompletedOnboarding": true }'
  $app = Start-Process $Exe -PassThru
  $null = $app.Handle
  $exit = $null
  while (-not [System.Threading.EventWaitHandle]::TryOpenExisting($request, [ref] $exit)) { Start-Sleep -Milliseconds 5 }
  $exit.Set() | Out-Null
  $exit.Dispose()
  if (-not $app.WaitForExit(30000)) { $app.Kill(); 'did not end' } else { $app.ExitCode }
}
"$Exe, version $((Get-Item $Exe).VersionInfo.ProductVersion)"
$codes | Group-Object | ForEach-Object { "ended with $($_.Name): $($_.Count) times" }
Get-WinEvent -FilterHashtable @{ LogName = 'Application'; Level = 1, 2 } -MaxEvents 60 -ErrorAction SilentlyContinue |
  Where-Object { $_.Message -like '*FluentTaskScheduler*' } | ForEach-Object { "--- $($_.ProviderName)"; ($_.Message -split "`n" | Select-Object -Skip 3 -First 5) -join "`n" }
exit 0
