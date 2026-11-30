#Requires -Version 7.4
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Version,
    [Parameter(Mandatory)][string]$SigningKeyPath,
    [Parameter(Mandatory)][string]$NotesPath,
    [string]$OutputRoot = 'publish/updates',
    [string[]]$RuntimeIdentifiers = @('win-x64', 'linux-x64'),
    [string]$KeyPasswordEnvironmentVariable = 'VISIONF_RELEASE_KEY_PASSWORD'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Import-Module (Join-Path $PSScriptRoot 'UpdateRelease.psm1') -Force -DisableNameChecking
Import-Module (Join-Path $PSScriptRoot 'ReleaseToolkit.psm1') -Force -DisableNameChecking
Assert-ReleaseVersion $Version
if (-not $IsWindows) { throw 'Build Native AOT bằng script này trên Windows x64; Linux dùng Docker.' }
$RuntimeIdentifiers = @(ConvertTo-ToolkitRids $RuntimeIdentifiers)
foreach ($command in @('git', 'dotnet')) { $null = Get-Command $command -ErrorAction Stop }
if ($RuntimeIdentifiers -contains 'linux-x64') { $null = Get-Command docker -ErrorAction Stop }
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$keyPath = Resolve-ToolkitPath $SigningKeyPath -OutsideRepository
$keyPrefix = [IO.Path]::TrimEndingDirectorySeparator($root) + [IO.Path]::DirectorySeparatorChar
if ($keyPath.StartsWith($keyPrefix, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Giữ khóa ký ở ngoài repository để khóa không lọt vào Git hoặc Docker build context.'
}
$notes = [IO.File]::ReadAllText((Resolve-ToolkitPath $NotesPath))
if ([Text.Encoding]::UTF8.GetByteCount($notes) -gt 8KB) { throw 'Ghi chú phát hành vượt giới hạn 8 KiB.' }
$OutputRoot = Resolve-ToolkitPath $OutputRoot
$releaseDirectory = Join-Path ([IO.Path]::GetFullPath($OutputRoot)) $Version
if (Test-Path -LiteralPath $releaseDirectory) { throw "Thư mục đích đã tồn tại: $releaseDirectory" }

Push-Location $root
$tempParent = [IO.Path]::GetTempPath().TrimEnd([IO.Path]::DirectorySeparatorChar)
$temp = Join-Path $tempParent ('tantien-release-' + [Guid]::NewGuid().ToString('N'))
$signingKey = $null
try {
    $dirty = @(git status --porcelain --untracked-files=normal)
    if ($LASTEXITCODE -ne 0 -or $dirty.Count -gt 0) { throw 'Repository chưa sạch. Commit toàn bộ mã nguồn trước khi phát hành.' }
    $commit = git rev-parse HEAD
    if ($LASTEXITCODE -ne 0) { throw 'Không đọc được Git HEAD.' }
    $tagCommit = git rev-parse --verify "refs/tags/v${Version}^{commit}"
    if ($LASTEXITCODE -ne 0 -or $tagCommit -cne $commit) { throw "HEAD phải trùng với Git tag v$Version." }
    if ($RuntimeIdentifiers -contains 'linux-x64') {
        $dockerOs = @(& docker info --format '{{.OSType}}' 2>$null)
        if ($LASTEXITCODE -ne 0 -or ($dockerOs -join '').Trim() -cne 'linux') { throw 'Cần Docker daemon Linux đang chạy.' }
    }
    if ($RuntimeIdentifiers -contains 'win-x64') {
        $vsWhere = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Microsoft Visual Studio/Installer/vswhere.exe'
        if (-not (Test-Path -LiteralPath $vsWhere)) { throw 'Thiếu Visual C++ Build Tools (vswhere).' }
        $vsPath = @(& $vsWhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath)
        if ($LASTEXITCODE -ne 0 -or $vsPath.Count -ne 1 -or -not $vsPath[0]) { throw 'Thiếu workload Visual C++ x64.' }
        Import-Module (Join-Path $vsPath[0] 'Common7/Tools/Microsoft.VisualStudio.DevShell.dll') -Force
        Enter-VsDevShell -VsInstallPath $vsPath[0] -Arch x64 -HostArch x64 -SkipAutomaticLocation
        if (-not (Get-Command cl.exe -ErrorAction SilentlyContinue)) { throw 'Không khởi tạo được C++ x64.' }
    }

    # Chỉ snapshot Git tag đi vào build, không sao chép secrets hoặc thư mục publish cũ.
    $null = [IO.Directory]::CreateDirectory($temp)
    $snapshot = Join-Path $temp 'source.zip'
    Invoke-ReleaseCommand -Command 'git' -Arguments @('archive', '--format=zip', "--output=$snapshot", "v$Version")
    $source = Join-Path $temp 'source'
    Expand-Archive -LiteralPath $snapshot -DestinationPath $source
    $signingKey = Read-ToolkitSigningKey $keyPath $KeyPasswordEnvironmentVariable
    $publicKey = [Convert]::ToBase64String($signingKey.ExportSubjectPublicKeyInfo())
    $build = Join-Path $temp 'build'
    $winApp = Join-Path $build 'win-x64/app'
    $winLauncher = Join-Path $build 'win-x64/launcher'
    $winHelper = Join-Path $build 'win-x64/printer-remote'
    $linux = Join-Path $build 'linux-x64'
    Push-Location $source
    try {
        if ($RuntimeIdentifiers -contains 'win-x64') {
            $common = @('-c', 'Release', '-r', 'win-x64', "-p:Version=$Version", "-p:UpdatePublicKey=$publicKey", '-p:SkipPrinterRemoteHelper=true')
            Invoke-ReleaseCommand -Command 'dotnet' -Arguments (@('publish', 'TanTienQR/TanTienQR.csproj') + $common + @('-o', $winApp))
            Invoke-ReleaseCommand -Command 'dotnet' -Arguments (@('publish', 'tools/TanTienLauncher/TanTienLauncher.csproj') + $common + @('-o', $winLauncher))
            # Helper COM/WinForms runs outside the AOT app, self-contained.
            Invoke-ReleaseCommand -Command 'dotnet' -Arguments (@('publish', 'tools/PrinterRemoteHost/PrinterRemoteHost.csproj') + $common + @(
                '--self-contained', 'true', '-p:PublishAot=false', '-p:PublishTrimmed=false',
                '-p:PublishSingleFile=true', '-p:IncludeNativeLibrariesForSelfExtract=true',
                '-p:EnableCompressionInSingleFile=true', '-p:DebugType=None', '-o', $winHelper))
            Copy-Item -LiteralPath (Join-Path $winHelper 'TanTien.PrinterRemoteHost.exe') -Destination $winApp
        }
        if ($RuntimeIdentifiers -contains 'linux-x64') {
            Invoke-ReleaseCommand -Command 'docker' -Arguments @('build', '-f', 'deploy/update/Dockerfile',
                '--target', 'export', '--build-arg', "RELEASE_VERSION=$Version", '--build-arg', "UPDATE_PUBLIC_KEY=$publicKey",
                '--output', "type=local,dest=$linux", '.')
        }
    }
    finally { Pop-Location }

    $bootstrapHashes = [ordered]@{}
    foreach ($rid in $RuntimeIdentifiers) {
        $ridBuild = Join-Path $build $rid
        $ridOutput = Join-Path $releaseDirectory $rid
        New-ReleasePackage -Version $Version -Rid $rid -AppDirectory (Join-Path $ridBuild 'app') `
            -LauncherDirectory (Join-Path $ridBuild 'launcher') -OutputDirectory $ridOutput -Notes $notes -SigningKey $signingKey
        Test-ReleaseArtifacts -Directory $ridOutput -Version $Version -Rid $rid -PublicKey $signingKey
        $bootstrapHashes[$rid] = Get-ReleaseHash (Join-Path $ridOutput 'bootstrap.zip')
    }
    [IO.File]::WriteAllText((Join-Path $releaseDirectory 'public-key.spki'), $publicKey)
    [IO.File]::WriteAllText((Join-Path $releaseDirectory 'release.json'), ([ordered]@{
        version = $Version
        tag = "v$Version"
        commit = $commit
        builtUtc = [DateTime]::UtcNow.ToString('O')
        runtimeIdentifiers = $RuntimeIdentifiers
        bootstrapSha256 = $bootstrapHashes
    } | ConvertTo-Json -Depth 4))
    Write-Host "Đã build và kiểm tra $($RuntimeIdentifiers -join ', '): $releaseDirectory"
    Write-Host 'Chưa tải gói lên GitHub và chưa công bố kênh.'
}
finally {
    if ($signingKey) { $signingKey.Dispose() }
    Pop-Location
    Remove-ReleaseTempDirectory -Directory $temp -Parent $tempParent -Prefix 'tantien-release-'
}
