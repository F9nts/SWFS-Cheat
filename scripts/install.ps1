param(
    [Parameter(Mandatory = $true)]
    [string]$GameDir
)

$ErrorActionPreference = "Stop"

$RepoRoot = Split-Path -Parent $PSScriptRoot
$Managed = Join-Path $GameDir "StarShipCitizenRemasteredUE5RemakeInRust_Data\Managed"
$Dll = Join-Path $Managed "Assembly-CSharp.dll"
$Backup = Join-Path $Managed "Assembly-CSharp.dll.original"
$Patched = "$Dll.patched"

if (-not (Test-Path $Dll)) {
    throw "Assembly-CSharp.dll not found at $Dll"
}

if (-not (Test-Path $Backup)) {
    Copy-Item $Dll $Backup
}

if (Test-Path $Patched) {
    Remove-Item $Patched -Force
}

dotnet run --project (Join-Path $RepoRoot "src\SWFSCheat") -- $Backup $Patched $Managed
Copy-Item $Patched $Dll -Force
Remove-Item $Patched -Force

Write-Host "Installed. In game: F7 antidote, F8 reveal, F9 unlock all scenes."
Write-Host "Original backup: $Backup"
