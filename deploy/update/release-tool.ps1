#Requires -Version 7.4
[CmdletBinding()]
param(
    [ValidateSet('Status','Plan','NewKey','KeyInfo','Build','Upload','BuildUpload','Promote','Withdraw')]
    [string]$Action = 'Status',
    [ValidateSet('Build','Upload','BuildUpload','Promote','Withdraw')][string]$Operation = 'BuildUpload',
    [string]$Version, [string]$SigningKeyPath, [string]$KeyDirectory, [string]$SourceSigningKeyPath,
    [string]$KeyPasswordEnvironmentVariable = 'VISIONF_RELEASE_KEY_PASSWORD',
    [string]$NotesPath, [string]$OutputRoot = 'publish/updates', [string]$ReleaseDirectory,
    [string[]]$RuntimeIdentifiers = @('win-x64'), [switch]$IncludeInstaller,
    [switch]$PilotVerified, [switch]$Json, [string]$LogPath
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$exitCode = 0; $data = $null; $errorMessage = $null; $requestedLogPath = $LogPath; $logPath = $null; $lock = $null
try {
    Import-Module (Join-Path $PSScriptRoot 'ReleaseToolkit.psm1') -Force -DisableNameChecking
    $rids = @(ConvertTo-ToolkitRids $RuntimeIdentifiers)
    $planArgs = @{
        Version = $Version; SigningKeyPath = $SigningKeyPath; KeyPasswordEnvironmentVariable = $KeyPasswordEnvironmentVariable
        NotesPath = $NotesPath; OutputRoot = $OutputRoot; ReleaseDirectory = $ReleaseDirectory
        RuntimeIdentifiers = $rids; IncludeInstaller = $IncludeInstaller; PilotVerified = $PilotVerified
    }
    switch ($Action) {
        'Status' { $data = Get-ToolkitStatus }
        'NewKey' { $data = New-ToolkitKeyBundle -KeyDirectory $KeyDirectory -SourceSigningKeyPath $SourceSigningKeyPath -KeyPasswordEnvironmentVariable $KeyPasswordEnvironmentVariable }
        'KeyInfo' { $data = Get-ToolkitKeyInfo -SigningKeyPath $SigningKeyPath -KeyPasswordEnvironmentVariable $KeyPasswordEnvironmentVariable }
        'Plan' { $data = Get-ToolkitPlan -Operation $Operation @planArgs }
        default {
            $plan = Get-ToolkitPlan -Operation $Action @planArgs
            if (-not $plan.canRun) { $data = $plan; throw ($plan.blockers -join [Environment]::NewLine) }
            $lock = Enter-ToolkitBuildLock
            $logDirectory = Resolve-ToolkitPath (Join-Path (Get-ToolkitRepoRoot) 'publish/release-tool-logs')
            $null = New-Item -ItemType Directory -Path $logDirectory -Force
            $logPath = if ($requestedLogPath) { Resolve-ToolkitPath $requestedLogPath }
                else { Join-Path $logDirectory ((Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + [Guid]::NewGuid().ToString('N') + '.log') }
            if ([IO.Path]::GetExtension($logPath) -ine '.log' -or (Test-Path -LiteralPath $logPath)) { throw 'LogPath phải là tệp .log mới, không ghi đè.' }
            if (-not (Test-Path -LiteralPath ([IO.Path]::GetDirectoryName($logPath)) -PathType Container)) { throw 'Thư mục cha LogPath chưa tồn tại.' }
            # All child streams go to a local ignored log. Stdout remains one JSON envelope.
            if ($Action -in @('Build','BuildUpload')) {
                & (Join-Path $PSScriptRoot 'build-release.ps1') -Version $Version -SigningKeyPath $plan.signingKeyPath `
                    -KeyPasswordEnvironmentVariable $KeyPasswordEnvironmentVariable -NotesPath $plan.notesPath `
                    -OutputRoot $plan.outputRoot -RuntimeIdentifiers $rids *> $logPath
                if ($IncludeInstaller) {
                    $installerArgs = @{ ReleaseDirectory = $plan.releaseDirectory }
                    if ($env:INNO_SETUP_COMPILER) { $installerArgs.InnoCompilerPath = $env:INNO_SETUP_COMPILER }
                    & (Join-Path $PSScriptRoot '../install/build-installer.ps1') @installerArgs *>> $logPath
                }
            }
            if ($Action -in @('Upload','BuildUpload','Promote','Withdraw')) {
                $publishArgs = @{ Action = if ($Action -eq 'BuildUpload') { 'Upload' } else { $Action }
                    Version = $Version; RuntimeIdentifiers = $rids }
                if ($Action -ne 'Withdraw') { $publishArgs.ReleaseDirectory = $plan.releaseDirectory }
                if ($NotesPath) { $publishArgs.NotesPath = Resolve-ToolkitPath $NotesPath }
                & (Join-Path $PSScriptRoot 'github-release.ps1') @publishArgs *>> $logPath
            }
            $data = [ordered]@{ version = $Version; releaseDirectory = $plan.releaseDirectory; runtimeIdentifiers = $rids
                channel = if ($Action -in @('Upload','BuildUpload')) { 'pilot' } elseif ($Action -eq 'Promote') { 'stable' } else { $null }
                fingerprintSha256 = $plan.fingerprintSha256 }
        }
    }
}
catch { $exitCode = 1; $errorMessage = $_.Exception.Message }
finally { if ($lock) { $lock.Dispose() } }
$result = [ordered]@{ success = $exitCode -eq 0; action = $Action; data = $data; error = $errorMessage; logPath = $logPath }
if ($Json) { $result | ConvertTo-Json -Depth 10 -Compress }
else {
    $result | ConvertTo-Json -Depth 10
    if ($logPath) { Write-Host "Nhật ký: $logPath" }
}
exit $exitCode
