[CmdletBinding()]
param(
    [string]$Message = 'Update VPN Desk',
    [switch]$CheckOnly
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$projectRoot = Split-Path -Parent $PSScriptRoot
$appRoot = Split-Path -Parent $projectRoot
$repository = if (Test-Path -LiteralPath (Join-Path $appRoot '.git')) { $appRoot } else { $projectRoot }
$gitOptions = @('-c', ('safe.directory=' + $appRoot.Replace('\', '/')), '-c', ('safe.directory=' + $repository.Replace('\', '/')), '-C', $repository)

function Invoke-UploadGit {
    & git @gitOptions @args
    if ($LASTEXITCODE -ne 0) { throw "Git failed (exit $LASTEXITCODE). Upload is incomplete." }
}

$worktree = Invoke-UploadGit rev-parse --show-toplevel
if (-not [string]::Equals([IO.Path]::GetFullPath($worktree).TrimEnd('\'), [IO.Path]::GetFullPath($appRoot).TrimEnd('\'), [StringComparison]::OrdinalIgnoreCase)) {
    throw "Unexpected Git work tree: $worktree"
}
$branch = Invoke-UploadGit branch --show-current
if ([string]::IsNullOrWhiteSpace($branch)) { throw 'Check out a branch before uploading.' }
$remote = Invoke-UploadGit remote get-url --push origin
if ([string]::IsNullOrWhiteSpace($Message)) { throw 'The commit message cannot be empty.' }
Invoke-UploadGit diff --check
Invoke-UploadGit diff --cached --check
Write-Host "Repository: $remote"
Write-Host "Branch: $branch"
Invoke-UploadGit status --short
if ($CheckOnly) {
    Write-Host 'Preflight passed. No files were changed or uploaded.'
    return
}

Write-Host 'Building and packaging VPN Desk...'
& powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $projectRoot 'scripts\Build.ps1') -Package
if ($LASTEXITCODE -ne 0) { throw 'Build failed. No commit or push was performed.' }

# Include root files when Git metadata is under development; honor Git ignore rules.
Invoke-UploadGit add --all -- ':(top)'
Invoke-UploadGit diff --cached --check
& git @gitOptions diff --cached --quiet
$diffCode = $LASTEXITCODE
if ($diffCode -eq 1) {
    Invoke-UploadGit commit -m $Message
} elseif ($diffCode -ne 0) {
    throw 'Unable to inspect staged changes.'
} else {
    Write-Host 'No new changes to commit.'
}

Invoke-UploadGit push --set-upstream origin ("HEAD:refs/heads/$branch")
$localHead = Invoke-UploadGit rev-parse HEAD
$remoteResult = @(Invoke-UploadGit ls-remote --exit-code origin ("refs/heads/$branch"))
if ($remoteResult.Count -ne 1 -or ($remoteResult[0] -split '\s+')[0] -ne $localHead) {
    throw 'The remote branch could not be verified against the local commit.'
}
Write-Host "Upload complete. Commit: $localHead"
