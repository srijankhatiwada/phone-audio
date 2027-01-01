# Registers Phone Audio with Windows for this user, which iPhone calls need. Requires Developer Mode.
# enable-calls.ps1 -Remove undoes it.
param([switch]$Remove)
$ErrorActionPreference = 'Stop'
if ($Remove) { Get-AppxPackage PhoneAudio.App | Remove-AppxPackage; 'Removed'; return }
Add-AppxPackage -Register "$PSScriptRoot\AppxManifest.xml" -ExternalLocation (Split-Path $PSScriptRoot)
(Get-AppxPackage PhoneAudio.App).PackageFamilyName
