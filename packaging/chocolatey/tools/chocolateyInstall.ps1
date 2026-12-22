$ErrorActionPreference = 'Stop'

$packageName   = 'fluenttaskscheduler'
$toolsDir      = "$(Split-Path -parent $MyInvocation.MyCommand.Definition)"
$version       = '2.0.0'

$isArm64 = ($env:PROCESSOR_ARCHITECTURE -eq 'ARM64') -or ($env:PROCESSOR_ARCHITEW6432 -eq 'ARM64')

$pkgUrl = "https://github.com/TRGamer-tech/FluentTaskScheduler/releases/download/V$version/Setup-x64.msi"
$pkgHash = '6A09BF9FFE020475075255D4126627B974056FD4AAEBF0604F9438A759E2245D'

if ($isArm64) {
    $pkgUrl = "https://github.com/TRGamer-tech/FluentTaskScheduler/releases/download/V$version/Setup-arm64.msi"
    $pkgHash = 'B2C13313E78E055C330F8C92227A8EC0CD34D7F6859A4D9C93D977FF30A2E770'
}

# Chocolatey's helpers take one installer for 32-bit and one for 64-bit Windows, and none for
# ARM64, so the 64-bit slot carries whichever installer was chosen above.
$packageArgs = @{
  packageName    = $packageName
  fileType       = 'msi'
  url64bit       = $pkgUrl
  checksum64     = $pkgHash
  checksumType64 = 'sha256'
  silentArgs     = '/qn /norestart'
  validExitCodes = @(0, 3010, 1641)
}

# Told nothing, the installer installs for the current user, next to an app that is installed for
# all users. That one is to be upgraded instead.
if (Test-Path 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\MSI:FluentTaskScheduler') {
    $packageArgs.silentArgs += ' ALLUSERS=1 MSIINSTALLPERUSER=""'
}

Install-ChocolateyPackage @packageArgs
