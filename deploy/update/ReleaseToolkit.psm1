#Requires -Version 7.4
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'UpdateRelease.psm1') -Force -DisableNameChecking

function Get-ToolkitRepoRoot { [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..')) }

function Resolve-ToolkitPath {
    param([Parameter(Mandatory)][string]$Path, [switch]$OutsideRepository)
    if (-not [IO.Path]::IsPathRooted($Path)) { $Path = Join-Path (Get-ToolkitRepoRoot) $Path }
    $full = [IO.Path]::GetFullPath($Path)
    $probe = $full
    while ($probe) {
        if (Test-Path -LiteralPath $probe) {
            $item = Get-Item -LiteralPath $probe -Force
            if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) {
                throw 'Không dùng symlink/junction trong đường dẫn phát hành hoặc khóa ký.'
            }
        }
        $parent = [IO.Path]::GetDirectoryName($probe)
        if ($parent -eq $probe) { break }
        $probe = $parent
    }
    if ($OutsideRepository) {
        $root = [IO.Path]::TrimEndingDirectorySeparator((Get-ToolkitRepoRoot))
        if ($full.Equals($root, [StringComparison]::OrdinalIgnoreCase) -or
            $full.StartsWith($root + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
            throw 'Khóa riêng và thư mục bàn giao phải nằm ngoài repository.'
        }
    }
    return $full
}

function Get-ToolkitPassword {
    param([string]$EnvironmentVariable = 'VISIONF_RELEASE_KEY_PASSWORD', [switch]$ForExport)
    if ($EnvironmentVariable -cnotmatch '^[A-Za-z_][A-Za-z0-9_]*$') { throw 'Tên biến môi trường mật khẩu không hợp lệ.' }
    $password = [Environment]::GetEnvironmentVariable($EnvironmentVariable, 'Process')
    if ([string]::IsNullOrEmpty($password) -or ($ForExport -and $password.Length -lt 16)) {
        throw "Đặt mật khẩu trong biến môi trường $EnvironmentVariable (tối thiểu 16 ký tự khi tạo bộ khóa)."
    }
    return $password
}

function Read-ToolkitSigningKey {
    param([Parameter(Mandatory)][string]$Path, [string]$PasswordEnvironmentVariable = 'VISIONF_RELEASE_KEY_PASSWORD')
    $resolved = Resolve-ToolkitPath $Path -OutsideRepository
    $item = Get-Item -LiteralPath $resolved
    if ($item.PSIsContainer -or $item.Length -gt 64KB) { throw 'Tệp khóa ký không hợp lệ.' }
    $rsa = [Security.Cryptography.RSA]::Create()
    try {
        $pem = [IO.File]::ReadAllText($resolved)
        if ($pem.Contains('-----BEGIN ENCRYPTED PRIVATE KEY-----')) {
            $password = Get-ToolkitPassword $PasswordEnvironmentVariable
            try { $rsa.ImportFromEncryptedPem($pem, $password) }
            finally { $password = $null }
        }
        else { $rsa.ImportFromPem($pem) }
        if ($rsa.KeySize -lt 3072) { throw 'Khóa RSA phải có ít nhất 3072 bit.' }
        $challenge = [Text.Encoding]::UTF8.GetBytes('VisionF release key validation v1')
        $signature = $rsa.SignData($challenge, [Security.Cryptography.HashAlgorithmName]::SHA256,
            [Security.Cryptography.RSASignaturePadding]::Pkcs1)
        if (-not $rsa.VerifyData($challenge, $signature, [Security.Cryptography.HashAlgorithmName]::SHA256,
            [Security.Cryptography.RSASignaturePadding]::Pkcs1)) { throw 'Không xác minh được cặp khóa ký.' }
        return $rsa
    }
    catch {
        $rsa.Dispose()
        throw 'Không mở được khóa riêng RSA >=3072 bit. Kiểm tra định dạng PEM và mật khẩu trong biến môi trường.'
    }
    finally { $pem = $null }
}

function Get-ToolkitKeyInfo {
    param([string]$SigningKeyPath, [string]$KeyPasswordEnvironmentVariable = 'VISIONF_RELEASE_KEY_PASSWORD')
    $path = Resolve-ToolkitPath $SigningKeyPath -OutsideRepository
    $rsa = Read-ToolkitSigningKey $path $KeyPasswordEnvironmentVariable
    try {
        $der = $rsa.ExportSubjectPublicKeyInfo()
        return [ordered]@{
            path = $path; privateKeyPath = $path; bits = $rsa.KeySize; hasPrivateKey = $true
            fingerprintSha256 = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($der)).ToLowerInvariant()
            publicKeySpki = [Convert]::ToBase64String($der)
        }
    }
    finally { $rsa.Dispose() }
}

function Set-ToolkitPrivateDirectory {
    param([string]$Path)
    if ($IsWindows) {
        $acl = [Security.AccessControl.DirectorySecurity]::new()
        $acl.SetAccessRuleProtection($true, $false)
        foreach ($sid in @([Security.Principal.WindowsIdentity]::GetCurrent().User,
            [Security.Principal.SecurityIdentifier]::new('S-1-5-18'))) {
            $rule = [Security.AccessControl.FileSystemAccessRule]::new($sid, 'FullControl',
                'ContainerInherit,ObjectInherit', 'None', 'Allow')
            $acl.AddAccessRule($rule)
        }
        [IO.FileSystemAclExtensions]::SetAccessControl([IO.DirectoryInfo]::new($Path), $acl)
    }
    else {
        [IO.File]::SetUnixFileMode($Path, [IO.UnixFileMode]::UserRead -bor [IO.UnixFileMode]::UserWrite -bor [IO.UnixFileMode]::UserExecute)
    }
}

function New-ToolkitKeyBundle {
    param([string]$KeyDirectory, [string]$SourceSigningKeyPath,
        [string]$KeyPasswordEnvironmentVariable = 'VISIONF_RELEASE_KEY_PASSWORD')
    $directory = Resolve-ToolkitPath $KeyDirectory -OutsideRepository
    if (Test-Path -LiteralPath $directory) { throw 'Thư mục bộ khóa đã tồn tại; không ghi đè.' }
    $parent = [IO.Path]::GetDirectoryName($directory)
    if (-not (Test-Path -LiteralPath $parent -PathType Container)) { throw 'Tạo thư mục cha của bộ khóa trước khi tiếp tục.' }
    $password = Get-ToolkitPassword $KeyPasswordEnvironmentVariable -ForExport
    $rsa = if ($SourceSigningKeyPath) { Read-ToolkitSigningKey $SourceSigningKeyPath $KeyPasswordEnvironmentVariable }
        else { [Security.Cryptography.RSA]::Create(3072) }
    try {
        $null = New-Item -ItemType Directory -Path $directory -ErrorAction Stop
        Set-ToolkitPrivateDirectory $directory
        $keyPath = Join-Path $directory 'update-private.encrypted.pem'
        $publicPath = Join-Path $directory 'public-key.spki'
        $pbe = [Security.Cryptography.PbeParameters]::new([Security.Cryptography.PbeEncryptionAlgorithm]::Aes256Cbc,
            [Security.Cryptography.HashAlgorithmName]::SHA256, 210000)
        $encrypted = $rsa.ExportEncryptedPkcs8PrivateKeyPem($password, $pbe)
        [IO.File]::WriteAllText($keyPath, $encrypted, [Text.UTF8Encoding]::new($false))
        $der = $rsa.ExportSubjectPublicKeyInfo()
        [IO.File]::WriteAllText($publicPath, [Convert]::ToBase64String($der), [Text.UTF8Encoding]::new($false))
        $info = [ordered]@{
            keyDirectory = $directory; privateKeyPath = $keyPath; publicKeyPath = $publicPath
            fingerprintSha256 = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($der)).ToLowerInvariant()
            bits = $rsa.KeySize; createdUtc = [DateTime]::UtcNow.ToString('O')
            importedExistingKey = [bool]$SourceSigningKeyPath
            algorithm = 'RSA-SHA256-PKCS1'; encryption = 'PKCS8-AES256-CBC-PBKDF2-SHA256-210000'
        }
        [IO.File]::WriteAllText((Join-Path $directory 'key-info.json'), ($info | ConvertTo-Json), [Text.UTF8Encoding]::new($false))
        return $info
    }
    finally { $rsa.Dispose(); $password = $null; $encrypted = $null }
}

function ConvertTo-ToolkitRids {
    param([string[]]$RuntimeIdentifiers)
    $seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $result = @()
    foreach ($token in $RuntimeIdentifiers) {
        foreach ($part in $token.Split(',')) {
            $rid = $part.Trim().ToLowerInvariant()
            if ($rid -cnotin @('win-x64', 'linux-x64') -or -not $seen.Add($rid)) {
                throw 'Chọn win-x64 và/hoặc linux-x64; không để rỗng hoặc lặp nền tảng.'
            }
            $result += $rid
        }
    }
    if ($result.Count -eq 0) { throw 'Cần chọn ít nhất một nền tảng.' }
    return $result
}

function Invoke-ToolkitExternal {
    param([string]$Command, [string[]]$Arguments)
    $result = @(& $Command @Arguments 2>&1)
    if ($LASTEXITCODE -ne 0) { throw "Lệnh $Command thất bại (exit $LASTEXITCODE)." }
    return ($result -join [Environment]::NewLine).Trim()
}

function Get-ToolkitStatus {
    $root = Get-ToolkitRepoRoot
    $git = [bool](Get-Command git -ErrorAction SilentlyContinue)
    $head = ''; $dirty = $true; $tags = @()
    if ($git) {
        $head = Invoke-ToolkitExternal git @('-C', $root, 'rev-parse', 'HEAD')
        $dirty = -not [string]::IsNullOrWhiteSpace((Invoke-ToolkitExternal git @('-C', $root, 'status', '--porcelain', '--untracked-files=normal')))
        $tagText = Invoke-ToolkitExternal git @('-C', $root, 'tag', '--list', 'v*', '--sort=-version:refname')
        $tags = @($tagText -split '\r?\n' | Where-Object { $_ -cmatch '^v[0-9]+\.[0-9]+\.[0-9]+$' } | ForEach-Object { $_.Substring(1) })
    }
    $suggested = '1.0.0'
    if ($tags.Count) {
        $latest = [version]$tags[0]
        if ($latest.Build -lt 65534) { $suggested = '{0}.{1}.{2}' -f $latest.Major,$latest.Minor,($latest.Build+1) }
    }
    $compiler = [Environment]::GetEnvironmentVariable('INNO_SETUP_COMPILER')
    $defaultKey = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'TanTienQR/release-keys/update-private.pem'
    return [ordered]@{
        repoRoot = $root; head = $head; dirty = $dirty; tags = $tags; suggestedVersion = $suggested
        tools = [ordered]@{ git = $git; dotnet = [bool](Get-Command dotnet -ErrorAction SilentlyContinue)
            gh = [bool](Get-Command gh -ErrorAction SilentlyContinue); docker = [bool](Get-Command docker -ErrorAction SilentlyContinue)
            inno = [bool]((Get-Command ISCC.exe -ErrorAction SilentlyContinue) -or ($compiler -and (Test-Path -LiteralPath $compiler -PathType Leaf))) }
        defaultSigningKeyPath = if (Test-Path -LiteralPath $defaultKey -PathType Leaf) { $defaultKey } else { '' }
    }
}

function Get-ToolkitPlan {
    param([string]$Operation = 'BuildUpload', [string]$Version, [string]$SigningKeyPath,
        [string]$KeyPasswordEnvironmentVariable = 'VISIONF_RELEASE_KEY_PASSWORD', [string]$NotesPath,
        [string]$OutputRoot = 'publish/updates', [string]$ReleaseDirectory,
        [string[]]$RuntimeIdentifiers = @('win-x64'), [switch]$IncludeInstaller, [switch]$PilotVerified)
    if ($Operation -cnotin @('Build','Upload','BuildUpload','Promote','Withdraw')) { throw 'Operation không hợp lệ.' }
    $blockers = [Collections.Generic.List[string]]::new()
    try { Assert-ReleaseVersion $Version } catch { $blockers.Add($_.Exception.Message) }
    $rids = @(ConvertTo-ToolkitRids $RuntimeIdentifiers)
    $status = Get-ToolkitStatus
    $output = Resolve-ToolkitPath $OutputRoot
    $directory = if ($ReleaseDirectory) { Resolve-ToolkitPath $ReleaseDirectory } else { Join-Path $output $Version }
    $building = $Operation -in @('Build','BuildUpload')
    if ($building -and $ReleaseDirectory -and $directory -ine (Join-Path $output $Version)) {
        $blockers.Add('Build luôn tạo OutputRoot/Version; không truyền ReleaseDirectory khác thư mục này.')
    }
    $publishing = $Operation -in @('Upload','BuildUpload','Promote','Withdraw')
    $keyInfo = $null; $notes = ''
    if ($building) {
        if (-not $SigningKeyPath) { $blockers.Add('Cần chọn tệp khóa ký riêng.') }
        else { try { $keyInfo = Get-ToolkitKeyInfo $SigningKeyPath $KeyPasswordEnvironmentVariable } catch { $blockers.Add($_.Exception.Message) } }
    }
    if ($building) {
        if (-not $IsWindows) { $blockers.Add('Build Native AOT qua toolkit này cần Windows x64.') }
        if (-not $status.tools.dotnet) { $blockers.Add('Thiếu .NET 10 SDK.') }
        else {
            try {
                if ((Invoke-ToolkitExternal dotnet @('--list-sdks')) -notmatch '(?m)^10\.') { $blockers.Add('Cần cài .NET 10 SDK.') }
            } catch { $blockers.Add('Không kiểm tra được .NET SDK.') }
        }
        if (Test-Path -LiteralPath $directory) { $blockers.Add('Thư mục phiên bản đầu ra đã tồn tại; không ghi đè.') }
        if (-not $NotesPath) { $blockers.Add('Cần tệp ghi chú phát hành UTF-8.') }
        else {
            try {
                $notes = Resolve-ToolkitPath $NotesPath
                if (-not (Test-Path -LiteralPath $notes -PathType Leaf) -or (Get-Item -LiteralPath $notes).Length -gt 8KB) {
                    throw 'Ghi chú phải là tệp tối đa 8 KiB.'
                }
            } catch { $blockers.Add('Không đọc được ghi chú hoặc tệp vượt 8 KiB.') }
        }
        if ($rids -contains 'win-x64') {
            $vswhere = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Microsoft Visual Studio/Installer/vswhere.exe'
            if (-not (Test-Path -LiteralPath $vswhere)) { $blockers.Add('Thiếu Visual C++ x64 Build Tools (vswhere).') }
        }
        if ($rids -contains 'linux-x64') {
            try {
                if (-not $status.tools.docker -or (Invoke-ToolkitExternal docker @('info','--format','{{.OSType}}')) -cne 'linux') {
                    $blockers.Add('Cần Docker daemon Linux đang chạy cho linux-x64.')
                }
            } catch { $blockers.Add('Docker daemon Linux chưa sẵn sàng.') }
        }
    }
    if ($IncludeInstaller -and $building) {
        if ($rids -notcontains 'win-x64') { $blockers.Add('Installer yêu cầu nền tảng win-x64.') }
        if (-not $status.tools.inno) { $blockers.Add('Thiếu ISCC.exe; đặt INNO_SETUP_COMPILER hoặc thêm vào PATH.') }
    }
    if ($Operation -eq 'Promote' -and -not $PilotVerified) { $blockers.Add('Promote yêu cầu -PilotVerified sau thử nghiệm pilot.') }
    if ($Operation -ne 'Withdraw') {
        if ($status.dirty) { $blockers.Add('Working tree phải sạch trước khi build/phát hành; commit phần source đã duyệt.') }
        if ($status.tools.git) {
            try {
                $commit = Invoke-ToolkitExternal git @('-C',$status.repoRoot,'rev-parse','--verify',"refs/tags/v${Version}^{commit}")
                if ($commit -cne $status.head) { $blockers.Add("Tag v$Version phải trỏ đúng HEAD.") }
            } catch { $blockers.Add("Thiếu Git tag v$Version tại HEAD.") }
        } else { $blockers.Add('Thiếu Git.') }
    }
    if ($publishing) {
        if (-not $status.tools.gh) { $blockers.Add('Thiếu GitHub CLI gh.') }
        else {
            try { $null = Invoke-ToolkitExternal gh @('auth','status','--hostname','github.com') } catch { $blockers.Add('GitHub CLI chưa đăng nhập github.com.') }
            try {
                $repo = (Invoke-ToolkitExternal gh @('repo','view','ErfanMNM/VisionF','--json','nameWithOwner,isPrivate')) | ConvertFrom-Json
                if ($repo.nameWithOwner -cne 'ErfanMNM/VisionF' -or $repo.isPrivate) { $blockers.Add('Repository phát hành phải là ErfanMNM/VisionF công khai.') }
            } catch { $blockers.Add('Không truy cập được repository phát hành trên GitHub.') }
            if ($Operation -in @('BuildUpload','Upload')) {
                try {
                    $releases = (Invoke-ToolkitExternal gh @('api','repos/ErfanMNM/VisionF/releases?per_page=100')) | ConvertFrom-Json -AsHashtable -NoEnumerate
                    if ($releases -isnot [array]) { throw 'Danh sách release không hợp lệ.' }
                    foreach ($release in $releases) {
                        if (-not $release.draft -and $release.tag_name -cmatch '^v([0-9]+\.[0-9]+\.[0-9]+)$') {
                            if ([version]$Version -le [version]$Matches[1]) { $blockers.Add("Phiên bản phải mới hơn release đã công bố $($release.tag_name)."); break }
                        }
                    }
                } catch { $blockers.Add('Không xác minh được phiên bản mới trên GitHub.') }
            }
        }
        if ($Operation -ne 'Withdraw' -and $status.tools.git) {
            try {
                $lines = Invoke-ToolkitExternal git @('-C',$status.repoRoot,'ls-remote','--tags','origin',"refs/tags/v$Version","refs/tags/v${Version}^{}")
                $refs = @($lines -split '\r?\n' | Where-Object { $_ })
                $peeled = @($refs | Where-Object { $_.EndsWith('^{}') })
                $remote = if ($peeled.Count) { ($peeled[0] -split '\s+')[0] } elseif ($refs.Count) { ($refs[0] -split '\s+')[0] } else { '' }
                if ($remote -cne $status.head) { $blockers.Add("Tag v$Version trên origin phải trỏ đúng HEAD; push tag đã duyệt trước.") }
            } catch { $blockers.Add('Không xác minh được tag trên origin.') }
        }
    }
    if ($Operation -in @('Upload','Promote')) {
        try {
            $metadata = Get-Content -LiteralPath (Join-Path $directory 'release.json') -Raw | ConvertFrom-Json -AsHashtable
            if ($metadata.version -cne $Version -or $metadata.tag -cne "v$Version" -or $metadata.commit -cne $status.head) {
                throw 'Release metadata không khớp version/tag/HEAD.'
            }
            $spki = [IO.File]::ReadAllText((Join-Path $directory 'public-key.spki')).Trim()
            if ($keyInfo -and $spki -cne $keyInfo.publicKeySpki) { throw 'Khóa đã chọn không khớp public-key.spki của release.' }
            $rsa = [Security.Cryptography.RSA]::Create()
            try {
                $rsa.ImportSubjectPublicKeyInfo([Convert]::FromBase64String($spki), [ref]$null)
                if ($rsa.KeySize -lt 3072) { throw 'Khóa xác minh release quá ngắn.' }
                foreach ($rid in $rids) {
                    Test-ReleaseArtifacts -Directory (Join-Path $directory $rid) -Version $Version -Rid $rid -PublicKey $rsa
                    if ((Get-ReleaseHash (Join-Path $directory "$rid/bootstrap.zip")) -cne $metadata.bootstrapSha256[$rid]) {
                        throw 'SHA256 bootstrap không khớp.'
                    }
                }
            } finally { $rsa.Dispose() }
        } catch { $blockers.Add('Artifact chưa hợp lệ: ' + $_.Exception.Message) }
    }
    return [ordered]@{
        operation = $Operation; version = $Version; runtimeIdentifiers = $rids; repoRoot = $status.repoRoot
        head = $status.head; outputRoot = $output; releaseDirectory = $directory; notesPath = $notes
        signingKeyPath = if ($keyInfo) { $keyInfo.path } else { $SigningKeyPath }
        fingerprintSha256 = if ($keyInfo) { $keyInfo.fingerprintSha256 } else { $null }
        includeInstaller = [bool]$IncludeInstaller; canRun = $blockers.Count -eq 0; blockers = @($blockers.ToArray())
        operations = @(
            if ($building) { 'Build from tagged source; sign and verify selected runtimes' }
            if ($building -and $IncludeInstaller) { 'Build Windows installer and checksum' }
            if ($Operation -in @('Upload','BuildUpload')) { 'Verify artifacts; upload GitHub draft; publish pilot' }
            if ($Operation -eq 'Promote') { 'Verify pilot; promote stable' }
            if ($Operation -eq 'Withdraw') { 'Withdraw entire release to draft' }
        )
    }
}

function Enter-ToolkitBuildLock {
    $hash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes((Get-ToolkitRepoRoot).ToLowerInvariant()))).Substring(0,16)
    $path = Join-Path ([IO.Path]::GetTempPath()) "visionf-release-$hash.lock"
    $null = Resolve-ToolkitPath $path
    try { return [IO.File]::Open($path, [IO.FileMode]::OpenOrCreate, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None) }
    catch { throw 'Một tiến trình toolkit đang giữ build slot. Chờ tiến trình đó kết thúc.' }
}

Export-ModuleMember -Function Get-ToolkitRepoRoot, Resolve-ToolkitPath, Read-ToolkitSigningKey,
    Get-ToolkitKeyInfo, New-ToolkitKeyBundle, ConvertTo-ToolkitRids, Get-ToolkitStatus,
    Get-ToolkitPlan, Enter-ToolkitBuildLock
