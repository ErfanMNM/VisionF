#Requires -Version 7.4
[CmdletBinding()]
param(
    [ValidatePattern('^(0|[1-9][0-9]{0,4})\.(0|[1-9][0-9]{0,4})\.(0|[1-9][0-9]{0,4})$')]
    [string]$Version = '1.0.0',
    [string]$SigningKeyPath,
    [string]$OutputDirectory
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Import-Module (Join-Path $PSScriptRoot '../update/UpdateRelease.psm1') -Force -DisableNameChecking
Assert-ReleaseVersion $Version

$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$repoPrefix = [IO.Path]::TrimEndingDirectorySeparator($repoRoot) + [IO.Path]::DirectorySeparatorChar
$localAppData = [Environment]::GetFolderPath([Environment+SpecialFolder]::LocalApplicationData)
$keyDirectory = Join-Path $localAppData 'TanTienQR/release-keys'
$defaultKeyPath = Join-Path $keyDirectory 'update-private.pem'
if (-not $SigningKeyPath) { $SigningKeyPath = $defaultKeyPath }
$SigningKeyPath = [IO.Path]::GetFullPath($SigningKeyPath)
if ($SigningKeyPath.StartsWith($repoPrefix, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Giữ khóa riêng bên ngoài repository.'
}

if (-not $OutputDirectory) {
    $OutputDirectory = Join-Path $repoRoot "publish/windows-installer/$Version"
}
if (-not [IO.Path]::IsPathRooted($OutputDirectory)) {
    $OutputDirectory = Join-Path $repoRoot $OutputDirectory
}
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
$publishPrefix = [IO.Path]::GetFullPath((Join-Path $repoRoot 'publish')) + [IO.Path]::DirectorySeparatorChar
if (-not $OutputDirectory.StartsWith($publishPrefix, [StringComparison]::OrdinalIgnoreCase)) {
    throw "Đầu ra local phải nằm dưới thư mục publish/: $OutputDirectory"
}
if (Test-Path -LiteralPath $OutputDirectory) {
    throw "Thư mục đầu ra đã tồn tại; không ghi đè: $OutputDirectory"
}

if (-not (Test-Path -LiteralPath $SigningKeyPath -PathType Leaf)) {
    if ($SigningKeyPath -cne $defaultKeyPath) { throw "Không tìm thấy khóa ký riêng: $SigningKeyPath" }
    $null = New-Item -ItemType Directory -Path $keyDirectory -Force
    $newKey = [Security.Cryptography.RSA]::Create(3072)
    try {
        [IO.File]::WriteAllText($SigningKeyPath, $newKey.ExportPkcs8PrivateKeyPem(),
            [Text.UTF8Encoding]::new($false))
    }
    finally { $newKey.Dispose() }
}

$signingKey = [Security.Cryptography.RSA]::Create()
$tempParent = [IO.Path]::GetTempPath().TrimEnd([IO.Path]::DirectorySeparatorChar)
$tempDirectory = Join-Path $tempParent ('tantien-windows-build-' + [Guid]::NewGuid().ToString('N'))
$buildDirectory = Join-Path $tempDirectory 'build'
$applicationDirectory = Join-Path $buildDirectory 'app'
$launcherDirectory = Join-Path $buildDirectory 'launcher'
$helperDirectory = Join-Path $buildDirectory 'printer-helper'
$sourceCommit = ''
$sourceDirty = $false

function Invoke-ReleaseCommand {
    param([string]$Command, [string[]]$Arguments)

    & $Command @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "Lệnh $Command thất bại (mã thoát $LASTEXITCODE)."
    }
}

try {
    $keyInfo = Get-Item -LiteralPath $SigningKeyPath
    if (($keyInfo.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
        $keyInfo.FullName.StartsWith($repoPrefix, [StringComparison]::OrdinalIgnoreCase)) {
        throw 'Khóa riêng không hợp lệ hoặc nằm trong repository.'
    }
    $signingKey.ImportFromPem([IO.File]::ReadAllText($keyInfo.FullName))
    if ($signingKey.KeySize -lt 3072) { throw 'Khóa phát hành RSA phải có tối thiểu 3072 bit.' }
    $publicKey = [Convert]::ToBase64String($signingKey.ExportSubjectPublicKeyInfo())

    $programFilesX86 = [Environment]::GetFolderPath([Environment+SpecialFolder]::ProgramFilesX86)
    $vsWhere = Join-Path $programFilesX86 'Microsoft Visual Studio\Installer\vswhere.exe'
    if (-not (Test-Path -LiteralPath $vsWhere)) {
        throw 'Thiếu Visual Studio Installer/vswhere và C++ Build Tools.'
    }
    $vsPath = (& $vsWhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath).Trim()
    if ($LASTEXITCODE -ne 0 -or -not $vsPath) {
        throw 'Thiếu workload C++ x64 cần thiết cho Native AOT.'
    }
    Import-Module (Join-Path $vsPath 'Common7\Tools\Microsoft.VisualStudio.DevShell.dll') -Force
    Enter-VsDevShell -VsInstallPath $vsPath -Arch x64 -HostArch x64 -SkipAutomaticLocation
    if (-not (Get-Command cl.exe -ErrorAction SilentlyContinue)) {
        throw 'Không khởi tạo được môi trường C++ x64.'
    }

    Push-Location $repoRoot
    try {
        $sourceCommit = (& git rev-parse HEAD).Trim()
        if ($LASTEXITCODE -ne 0 -or -not $sourceCommit) { throw 'Không xác minh được Git HEAD.' }
        $sourceStatus = @(& git status --porcelain --untracked-files=all)
        if ($LASTEXITCODE -ne 0) { throw 'Không thể kiểm tra working tree.' }
        $sourceDirty = $sourceStatus.Count -gt 0
        $null = [IO.Directory]::CreateDirectory($buildDirectory)
        $common = @('-c', 'Release', '-r', 'win-x64', "-p:Version=$Version",
            "-p:UpdatePublicKey=$publicKey", '-p:SkipPrinterRemoteHelper=true')

        Invoke-ReleaseCommand -Command 'dotnet' -Arguments (
            @('publish', 'TanTienQR/TanTienQR.csproj') + $common + @('-o', $applicationDirectory))
        Invoke-ReleaseCommand -Command 'dotnet' -Arguments (
            @('publish', 'tools/TanTienLauncher/TanTienLauncher.csproj') + $common + @('-o', $launcherDirectory))
        Invoke-ReleaseCommand -Command 'dotnet' -Arguments (@(
            'publish', 'tools/PrinterRemoteHost/PrinterRemoteHost.csproj',
            '-c', 'Release', '-r', 'win-x64', "-p:Version=$Version",
            '--self-contained', 'true', '-p:PublishAot=false', '-p:PublishTrimmed=false',
            '-p:PublishSingleFile=true', '-p:IncludeNativeLibrariesForSelfExtract=true',
            '-p:EnableCompressionInSingleFile=true', '-p:DebugType=None',
            '-o', $helperDirectory
        ))
        Copy-Item -LiteralPath (Join-Path $helperDirectory 'TanTien.PrinterRemoteHost.exe') -Destination $applicationDirectory

        $platformOutput = Join-Path $OutputDirectory 'win-x64'
        New-ReleasePackage -Version $Version -Rid 'win-x64' -AppDirectory $applicationDirectory -LauncherDirectory $launcherDirectory -OutputDirectory $platformOutput -Notes "Bản cài Windows x64 $Version." -SigningKey $signingKey
        Test-ReleaseArtifacts -Directory $platformOutput -Version $Version -Rid 'win-x64' -PublicKey $signingKey

        [IO.File]::WriteAllText((Join-Path $OutputDirectory 'public-key.spki'), $publicKey,
            [Text.UTF8Encoding]::new($false))
        [IO.File]::WriteAllText((Join-Path $OutputDirectory 'release.json'), ([ordered]@{
            version = $Version
            tag = 'local'
            localBuild = $true
            commit = $sourceCommit
            workingTreeClean = -not $sourceDirty
            builtUtc = [DateTime]::UtcNow.ToString('O')
            bootstrapSha256 = [ordered]@{
                'win-x64' = Get-ReleaseHash (Join-Path $platformOutput 'bootstrap.zip')
            }
        } | ConvertTo-Json -Depth 4), [Text.UTF8Encoding]::new($false))
    }
    finally { Pop-Location }

    $installerArguments = @{
        ReleaseDirectory = $OutputDirectory
        OutputDirectory = Join-Path $OutputDirectory 'installer'
    }
    $innoCompiler = $env:INNO_SETUP_COMPILER
    if (-not $innoCompiler) {
        $localCompiler = Join-Path $localAppData 'Programs/Inno Setup 7/ISCC.exe'
        if (Test-Path -LiteralPath $localCompiler -PathType Leaf) { $innoCompiler = $localCompiler }
    }
    if ($innoCompiler) { $installerArguments.InnoCompilerPath = $innoCompiler }
    & (Get-Command pwsh).Source -NoProfile -File (Join-Path $PSScriptRoot 'build-installer.ps1') @installerArguments
    if ($LASTEXITCODE -ne 0) { throw "Tạo Windows installer thất bại (mã thoát $LASTEXITCODE)." }

    $installerPath = Join-Path $OutputDirectory "installer/TanTienQR-$Version-win-x64-setup.exe"
    Write-Host "Đã tạo bộ cài local: $installerPath"
    Write-Host "Khóa phát hành riêng (chỉ lưu ngoài repository): $SigningKeyPath"
    Write-Host 'Bản local chưa tạo Git tag hoặc GitHub Release và không tự xuất bản.'
}
finally {
    $signingKey.Dispose()
    Remove-ReleaseTempDirectory -Directory $tempDirectory -Parent $tempParent -Prefix 'tantien-windows-build-'
}
