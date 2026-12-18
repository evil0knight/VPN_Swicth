[CmdletBinding()]
param([switch]$Package)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$projectRoot = Split-Path -Parent $PSScriptRoot
$appRoot = if ((Split-Path -Leaf $projectRoot) -eq 'development') { Split-Path -Parent $projectRoot } else { $projectRoot }
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) { $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
if (-not (Test-Path -LiteralPath $compiler)) { throw '.NET Framework 4.x compiler was not found.' }
$output = Join-Path $projectRoot 'bin'
New-Item -ItemType Directory -Path $output -Force | Out-Null
$iconPath = Join-Path $output 'VpnDesk.ico'
& (Join-Path $PSScriptRoot 'BuildIcon.ps1') -Source (Join-Path $projectRoot 'assets\VpnDesk.png') -Destination $iconPath
$references = @('/r:System.dll','/r:System.Core.dll','/r:System.Drawing.dll','/r:System.Windows.Forms.dll','/r:System.Runtime.Serialization.dll','/r:System.ServiceProcess.dll','/r:System.Xml.dll')
$sources = @(Get-ChildItem -LiteralPath (Join-Path $projectRoot 'src') -Filter '*.cs' | ForEach-Object { $_.FullName })
$binary = Join-Path $output 'VpnDesk.exe'
& $compiler /nologo /utf8output /codepage:65001 /optimize+ /target:winexe "/out:$binary" "/win32manifest:$projectRoot\src\app.manifest" "/win32icon:$iconPath" @references @sources
if ($LASTEXITCODE -ne 0) { throw 'Application compilation failed.' }
$deployPath = Join-Path $appRoot 'VPN Desk.exe'
$backupRoot = Join-Path $appRoot 'backups'
if (Test-Path -LiteralPath $deployPath) {
    $programBackups = Join-Path $backupRoot 'programs'
    New-Item -ItemType Directory -Path $programBackups -Force | Out-Null
    $oldVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo($deployPath).FileVersion
    $oldCopy = Join-Path $programBackups ('VPNDesk-' + $oldVersion + '-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '.exe')
    Copy-Item -LiteralPath $deployPath -Destination $oldCopy
}
try {
    Copy-Item -LiteralPath $binary -Destination $deployPath -Force
    Write-Host "Built $deployPath"
} catch [System.IO.IOException] {
    $pending = Join-Path $backupRoot 'pending'
    New-Item -ItemType Directory -Path $pending -Force | Out-Null
    Copy-Item -LiteralPath $binary -Destination (Join-Path $pending 'VPN Desk.exe') -Force
    Write-Warning 'The application is running. Pending update saved under backups\pending. Exit the tray application and rebuild to apply it; no extra root EXE was created.'
}
if ($Package) {
    $releases = Join-Path $appRoot 'releases'
    $stagingRoot = [IO.Path]::GetFullPath((Join-Path $backupRoot 'build-temp'))
    $stage = [IO.Path]::GetFullPath((Join-Path $stagingRoot ([Guid]::NewGuid().ToString('N'))))
    New-Item -ItemType Directory -Path $releases -Force | Out-Null
    $runtime = Join-Path $stage 'runtime'
    $source = Join-Path $stage 'source'
    New-Item -ItemType Directory -Path $runtime,$source -Force | Out-Null
    try {
        Copy-Item -LiteralPath $binary -Destination (Join-Path $runtime 'VPN Desk.exe')
        New-Item -ItemType Directory -Path (Join-Path $runtime 'scripts') -Force | Out-Null
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Scan-VPNs.ps1') -Destination (Join-Path $runtime 'scripts')
        foreach ($name in @('README.md','LICENSE')) {
            [IO.File]::Copy((Join-Path $appRoot $name), (Join-Path $runtime $name))
        }
        New-Item -ItemType Directory -Path (Join-Path $runtime 'development\docs') -Force | Out-Null
        Copy-Item -LiteralPath (Join-Path $projectRoot 'docs\preview.png') -Destination (Join-Path $runtime 'development\docs')
        $files = @('.gitignore','.gitattributes','.github\workflows\windows.yml','README.md','LICENSE','AGENTS.md','development\docs\CONTRIBUTING.md','development\docs\CHANGELOG.md','development\assets\VpnDesk.png','development\assets\VpnDesk.svg','development\docs\preview.png','development\docs\release-v0.3.2.md')
        $files += @(Get-ChildItem -LiteralPath $PSScriptRoot -File | ForEach-Object { 'development\scripts\' + $_.Name })
        $files += @(Get-ChildItem -LiteralPath (Join-Path $projectRoot 'src') -File | ForEach-Object { 'development\src\' + $_.Name })
        foreach ($relative in $files) {
            $destination = Join-Path $source $relative
            New-Item -ItemType Directory -Path (Split-Path -Parent $destination) -Force | Out-Null
            [IO.File]::Copy((Join-Path $appRoot $relative), $destination)
        }
        # Distribute only the repository's apps note, never the user's application directories.
        $appsNotes = @(Get-ChildItem -LiteralPath (Join-Path $appRoot 'apps') -File -Filter '*.md')
        if ($appsNotes.Count -ne 1) { throw 'The source apps template must contain exactly one Markdown note.' }
        foreach ($destinationRoot in @($runtime,$source)) {
            $templateDirectory = Join-Path $destinationRoot 'apps'
            New-Item -ItemType Directory -Path $templateDirectory -Force | Out-Null
            Copy-Item -LiteralPath $appsNotes[0].FullName -Destination $templateDirectory
            foreach ($folder in @('apps','data','backups','releases')) {
                $placeholderDirectory = Join-Path $destinationRoot $folder
                New-Item -ItemType Directory -Path $placeholderDirectory -Force | Out-Null
                Copy-Item -LiteralPath (Join-Path $appRoot ($folder+'\.gitkeep')) -Destination $placeholderDirectory
            }
        }
        foreach ($pair in @(@($runtime,'VpnDesk-windows.zip'),@($source,'VpnDesk-source.zip'))) {
            $archive = Join-Path $releases $pair[1]
            if (Test-Path -LiteralPath $archive) {
                $releaseBackups = Join-Path $backupRoot 'releases'
                New-Item -ItemType Directory -Path $releaseBackups -Force | Out-Null
                Copy-Item -LiteralPath $archive -Destination (Join-Path $releaseBackups ((Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $pair[1]))
            }
            # Compress-Archive skips hidden files. Clear the flag only on staged copies.
            Get-ChildItem -LiteralPath $pair[0] -Force -Recurse -Hidden | ForEach-Object {
                $_.Attributes = $_.Attributes -band (-bnot [IO.FileAttributes]::Hidden)
            }
            Compress-Archive -Path (Join-Path $pair[0] '*') -DestinationPath $archive -Force
            Write-Host "Packaged $archive"
        }
        $checksumLines = foreach ($name in @('VpnDesk-windows.zip','VpnDesk-source.zip')) {
            $hash = (Get-FileHash -LiteralPath (Join-Path $releases $name) -Algorithm SHA256).Hash.ToLowerInvariant()
            $hash + '  ' + $name
        }
        [IO.File]::WriteAllLines((Join-Path $releases 'SHA256SUMS.txt'), [string[]]$checksumLines, (New-Object Text.UTF8Encoding($false)))
    } finally {
        # Delete only this tool-created, validated staging directory; never an application or source directory.
        $prefix = $stagingRoot.TrimEnd('\') + '\'
        $leaf = Split-Path -Leaf $stage
        if (-not $stage.StartsWith($prefix,[StringComparison]::OrdinalIgnoreCase) -or $leaf -notmatch '^[0-9a-f]{32}$') { throw 'Unsafe staging cleanup target.' }
        if (Test-Path -LiteralPath $stage) {
            # Antivirus/indexing can briefly hold freshly packaged directories open.
            for ($attempt = 0; $attempt -lt 5; $attempt++) {
                try { Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction Stop; break }
                catch [System.IO.IOException] {
                    if ($attempt -eq 4) { Write-Warning "Packages are complete; temporary directory is still locked: $stage"; break }
                    Start-Sleep -Milliseconds 300
                }
            }
        }
    }
}
