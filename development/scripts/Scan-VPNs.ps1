[CmdletBinding()]
param([string]$Folder)
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$appRoot = if ((Split-Path -Leaf $projectRoot) -eq 'development') { Split-Path -Parent $projectRoot } else { $projectRoot }
if ([string]::IsNullOrWhiteSpace($Folder)) { $Folder = Join-Path $appRoot 'apps' }
if (-not (Test-Path -LiteralPath $Folder -PathType Container)) {
    if ($Folder -eq (Join-Path $appRoot 'apps')) { New-Item -ItemType Directory -Path $Folder -Force | Out-Null }
    else { throw "Folder not found: $Folder" }
}
$app = Join-Path $appRoot 'VPN Desk.exe'
if (-not (Test-Path -LiteralPath $app)) { & (Join-Path $PSScriptRoot 'Build.ps1') }
$full = (Get-Item -LiteralPath $Folder).FullName
# Arguments are passed directly to the executable; no shell evaluates the folder name.
Start-Process -FilePath $app -ArgumentList @('--scan', ('"' + $full + '"')) -WorkingDirectory $appRoot
Write-Host 'Scan requested. The application will scan, save new entries, and display the result.'
