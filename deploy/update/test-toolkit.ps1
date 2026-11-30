#Requires -Version 7.4
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Import-Module (Join-Path $PSScriptRoot 'ReleaseToolkit.psm1') -Force -DisableNameChecking
Import-Module (Join-Path $PSScriptRoot 'UpdateRelease.psm1') -Force -DisableNameChecking
$passed = 0
function Assert-That([bool]$Condition, [string]$Name) {
    if (-not $Condition) { throw "FAILED: $Name" }
    $script:passed++; Write-Host "PASS $Name"
}
function Assert-Rejected([scriptblock]$Body, [string]$Name) {
    $rejected = $false
    try { $null = & $Body } catch { $rejected = $true }
    Assert-That $rejected $Name
}
function Invoke-Cli([string[]]$Arguments) {
    $start = [Diagnostics.ProcessStartInfo]::new((Get-Process -Id $PID).Path)
    $start.UseShellExecute = $false; $start.CreateNoWindow = $true
    $start.RedirectStandardOutput = $true; $start.RedirectStandardError = $true
    foreach ($arg in (@('-NoLogo','-NoProfile','-File',(Join-Path $PSScriptRoot 'release-tool.ps1'),'-Json') + $Arguments)) {
        $start.ArgumentList.Add($arg)
    }
    $process = [Diagnostics.Process]::Start($start)
    $outTask = $process.StandardOutput.ReadToEndAsync(); $errTask = $process.StandardError.ReadToEndAsync()
    if (-not $process.WaitForExit(60000)) { $process.Kill($true); throw 'CLI test exceeded 60 seconds.' }
    $stdout = $outTask.GetAwaiter().GetResult(); $stderr = $errTask.GetAwaiter().GetResult()
    $result = [pscustomobject]@{ code = $process.ExitCode; stdout = $stdout; stderr = $stderr; json = ($stdout | ConvertFrom-Json -AsHashtable) }
    $process.Dispose()
    return $result
}
$tempParent = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath())
$temp = Join-Path $tempParent ('visionf-toolkit-test-' + [Guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $temp
$savedPassword = [Environment]::GetEnvironmentVariable('VISIONF_RELEASE_KEY_PASSWORD')
$env:VISIONF_RELEASE_KEY_PASSWORD = [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
try {
    foreach ($file in @('release-tool.ps1','ReleaseToolkit.psm1','build-release.ps1')) {
        $tokens = $null; $errors = $null
        $null = [Management.Automation.Language.Parser]::ParseFile((Join-Path $PSScriptRoot $file), [ref]$tokens, [ref]$errors)
        Assert-That ($errors.Count -eq 0) "Parse $file"
    }
    # Match CLI -> build-release's nested module loading order. -Force on a
    # shared dependency unloads caller commands in PowerShell; validation must
    # reach Assert-ReleaseVersion rather than fail with CommandNotFoundException.
    $importError = ''
    try {
        & (Join-Path $PSScriptRoot 'build-release.ps1') -Version 'invalid' -SigningKeyPath 'unused.pem' -NotesPath 'unused.md'
    } catch { $importError = $_.Exception.Message }
    Assert-That ($importError -like '*Phiên bản phải có dạng*' -and $importError -notlike '*not recognized*') 'Build script nested import preserves release validation commands'
    Assert-That ((@(ConvertTo-ToolkitRids @('WIN-X64,linux-x64')) -join ',') -ceq 'win-x64,linux-x64') 'Native -File comma RID representation'
    Assert-Rejected { ConvertTo-ToolkitRids @('win-x64','WIN-X64') } 'Duplicate RID refused'
    Assert-Rejected { ConvertTo-ToolkitRids @('win-x64,') } 'Empty RID refused'
    Assert-Rejected { ConvertTo-ToolkitRids @('osx-arm64') } 'Unsupported RID refused'
    Assert-Rejected { Resolve-ToolkitPath (Get-ToolkitRepoRoot) -OutsideRepository } 'Repository root refused for key custody'
    Assert-Rejected { Resolve-ToolkitPath (Join-Path (Get-ToolkitRepoRoot) 'keys-test') -OutsideRepository } 'Repository child refused for key custody'
    $bundle = New-ToolkitKeyBundle -KeyDirectory (Join-Path $temp 'new-key')
    Assert-That (Test-Path -LiteralPath $bundle.privateKeyPath -PathType Leaf) 'Encrypted private key created'
    Assert-That ([IO.File]::ReadAllText($bundle.privateKeyPath).StartsWith('-----BEGIN ENCRYPTED PRIVATE KEY-----')) 'PKCS8 encrypted PEM header'
    Assert-That ($bundle.bits -ge 3072 -and -not $bundle.importedExistingKey) 'RSA size and new identity metadata'
    Assert-That ((Get-ChildItem -LiteralPath $bundle.keyDirectory -File).Count -eq 3) 'Only encrypted key, public SPKI and metadata emitted'
    $info = Get-ToolkitKeyInfo $bundle.privateKeyPath
    Assert-That ($info.hasPrivateKey -and $info.fingerprintSha256 -ceq $bundle.fingerprintSha256) 'Decrypt and sign/verify roundtrip'
    Assert-That ([IO.File]::ReadAllText($bundle.publicKeyPath) -ceq $info.publicKeySpki) 'Public-key base64 DER matches selected private key'
    Assert-Rejected { New-ToolkitKeyBundle -KeyDirectory $bundle.keyDirectory } 'Existing custody directory refused'
    if ($IsWindows) {
        $acl = Get-Acl -LiteralPath $bundle.keyDirectory
        Assert-That $acl.AreAccessRulesProtected 'Custody directory disables inherited ACL'
    }
    $imported = New-ToolkitKeyBundle -KeyDirectory (Join-Path $temp 'imported-key') -SourceSigningKeyPath $bundle.privateKeyPath
    Assert-That ($imported.importedExistingKey -and $imported.fingerprintSha256 -ceq $bundle.fingerprintSha256) 'Re-export preserves signing identity'
    $correctPassword = $env:VISIONF_RELEASE_KEY_PASSWORD
    $env:VISIONF_RELEASE_KEY_PASSWORD = 'wrong-password-for-fixture'
    Assert-Rejected { Get-ToolkitKeyInfo $bundle.privateKeyPath } 'Wrong decrypt password refused'
    $env:VISIONF_RELEASE_KEY_PASSWORD = 'short'
    Assert-Rejected { New-ToolkitKeyBundle -KeyDirectory (Join-Path $temp 'short-password') } 'Weak export password refused'
    Assert-That (-not (Test-Path -LiteralPath (Join-Path $temp 'short-password'))) 'Weak password creates no directory'
    $env:VISIONF_RELEASE_KEY_PASSWORD = $correctPassword
    $rsa = Read-ToolkitSigningKey $bundle.privateKeyPath
    try {
        $plainPath = Join-Path $temp 'legacy-private.pem'
        [IO.File]::WriteAllText($plainPath, $rsa.ExportPkcs8PrivateKeyPem())
        $legacyInfo = Get-ToolkitKeyInfo $plainPath
        Assert-That ($legacyInfo.fingerprintSha256 -ceq $bundle.fingerprintSha256) 'Legacy plaintext PEM input remains supported'
    } finally { $rsa.Dispose() }
    $publicOnly = Join-Path $temp 'public-only.pem'
    [IO.File]::WriteAllText($publicOnly, "-----BEGIN PUBLIC KEY-----`n$($info.publicKeySpki)`n-----END PUBLIC KEY-----")
    Assert-Rejected { Get-ToolkitKeyInfo $publicOnly } 'Public-only key cannot sign'
    $invalid = Join-Path $temp 'invalid.pem'; [IO.File]::WriteAllText($invalid, 'not a key')
    Assert-Rejected { Get-ToolkitKeyInfo $invalid } 'Invalid key rejected'
    $weak = [Security.Cryptography.RSA]::Create(2048)
    try {
        $weakPath = Join-Path $temp 'weak.pem'; [IO.File]::WriteAllText($weakPath, $weak.ExportPkcs8PrivateKeyPem())
        Assert-Rejected { Get-ToolkitKeyInfo $weakPath } 'RSA 2048 rejected'
    } finally { $weak.Dispose() }
    $lock = Enter-ToolkitBuildLock
    try { Assert-Rejected { Enter-ToolkitBuildLock } 'Second concurrent toolkit build refused' }
    finally { $lock.Dispose() }
    $lock = Enter-ToolkitBuildLock; $lock.Dispose()
    Assert-That $true 'Build lock available after disposal'
    $status = Invoke-Cli @('-Action','Status')
    Assert-That ($status.code -eq 0 -and $status.json.success -and $status.json.action -ceq 'Status') 'CLI Status success protocol'
    Assert-That (@($status.json.Keys).Count -eq 5 -and $status.json.ContainsKey('logPath') -and $status.json.ContainsKey('error')) 'JSON envelope contract'
    Assert-That ($status.json.data.tags -is [array] -and $status.json.data.tools.ContainsKey('dotnet')) 'Status version suggestions and tool inventory'
    Assert-That ([string]::IsNullOrWhiteSpace($status.stderr)) 'CLI Status no stray stderr'
    $keyCli = Invoke-Cli @('-Action','KeyInfo','-SigningKeyPath',$bundle.privateKeyPath)
    Assert-That ($keyCli.code -eq 0 -and $keyCli.json.data.fingerprintSha256 -ceq $bundle.fingerprintSha256) 'CLI encrypted key roundtrip'
    Assert-That (-not $keyCli.stdout.Contains($correctPassword) -and -not $keyCli.stdout.Contains('PRIVATE KEY')) 'CLI never returns private material or password'
    $badCli = Invoke-Cli @('-Action','KeyInfo','-SigningKeyPath',$invalid)
    Assert-That ($badCli.code -eq 1 -and -not $badCli.json.success -and $badCli.json.error) 'Failure emits JSON and nonzero exit'
    $badRid = Invoke-Cli @('-Action','Status','-RuntimeIdentifiers','win-x64,win-x64')
    Assert-That ($badRid.code -eq 1 -and -not $badRid.json.success) 'CLI duplicate RID machine failure'
    $plan = Invoke-Cli @('-Action','Plan','-Operation','Build','-Version','1.2.3','-RuntimeIdentifiers','win-x64,linux-x64',
        '-SigningKeyPath',$bundle.privateKeyPath,'-NotesPath',(Join-Path (Get-ToolkitRepoRoot) 'README.md'),'-ReleaseDirectory',(Join-Path $temp 'wrong-output'))
    Assert-That ($plan.code -eq 0 -and $plan.json.success -and -not $plan.json.data.canRun) 'Plan succeeds with structured blockers'
    Assert-That (@($plan.json.data.blockers | Where-Object { $_ -like '*OutputRoot/Version*' }).Count -eq 1) 'Build output override mismatch blocked'
    Assert-That ($plan.json.data.runtimeIdentifiers.Count -eq 2) 'CLI plan receives both runtime identifiers'
    Assert-That (-not (Test-Path -LiteralPath (Join-Path $temp 'wrong-output'))) 'Plan is read-only'
    $build = Invoke-Cli @('-Action','Build','-Version','bad-version')
    Assert-That ($build.code -eq 1 -and -not $build.json.success -and -not $build.json.data.canRun) 'Invalid build fails before real build starts'

    # Exercise upload preflight against real signed fixtures and isolated external
    # command replies. No Git refs, services or real release assets are mutated.
    $app = Join-Path $temp 'fixture-app'; $launcher = Join-Path $temp 'fixture-launcher'
    $null = New-Item -ItemType Directory -Path $app,$launcher
    [IO.File]::WriteAllText((Join-Path $app 'TanTienQR.exe'), 'fixture app')
    [IO.File]::WriteAllText((Join-Path $launcher 'TanTienLauncher.exe'), 'fixture launcher')
    $release = Join-Path $temp 'fixture-release'
    $rsa = Read-ToolkitSigningKey $bundle.privateKeyPath
    try { New-ReleasePackage -Version '1.2.3' -Rid 'win-x64' -AppDirectory $app -LauncherDirectory $launcher -OutputDirectory (Join-Path $release 'win-x64') -Notes 'fixture' -SigningKey $rsa }
    finally { $rsa.Dispose() }
    [IO.File]::WriteAllText((Join-Path $release 'public-key.spki'), $info.publicKeySpki)
    $fixtureHead = 'a' * 40
    $metadata = @{version='1.2.3';tag='v1.2.3';commit=$fixtureHead;bootstrapSha256=@{'win-x64'=(Get-ReleaseHash (Join-Path $release 'win-x64/bootstrap.zip'))}}
    [IO.File]::WriteAllText((Join-Path $release 'release.json'), ($metadata | ConvertTo-Json -Depth 5))
    $toolkit = Get-Module ReleaseToolkit
    & $toolkit {
        $script:ToolkitTestPublished = '[]'; $script:ToolkitTestRemoteHead = 'a' * 40
        function script:Get-ToolkitStatus {
            [ordered]@{repoRoot=(Get-ToolkitRepoRoot);head=('a'*40);dirty=$false;tags=@();suggestedVersion='1.2.3';tools=@{git=$true;dotnet=$true;gh=$true;docker=$false;inno=$false}}
        }
        function script:Invoke-ToolkitExternal([string]$Command,[string[]]$Arguments) {
            if ($Command -eq 'dotnet') { return '10.0.403 [fixture]' }
            if ($Command -eq 'git' -and $Arguments -contains 'ls-remote') { return "$script:ToolkitTestRemoteHead`trefs/tags/v1.2.3" }
            if ($Command -eq 'git') { return ('a'*40) }
            if ($Command -eq 'gh' -and $Arguments[0] -eq 'auth') { return '' }
            if ($Command -eq 'gh' -and $Arguments[0] -eq 'repo') { return '{"nameWithOwner":"ErfanMNM/VisionF","isPrivate":false}' }
            if ($Command -eq 'gh' -and $Arguments[0] -eq 'api') { return $script:ToolkitTestPublished }
            throw 'Unexpected fixture command.'
        }
    }
    $uploadPlan = Get-ToolkitPlan -Operation Upload -Version '1.2.3' -ReleaseDirectory $release -SigningKeyPath 'stale-missing-private.pem' -IncludeInstaller
    Assert-That $uploadPlan.canRun 'Upload verifies real fixture without private key or compiler requirement'
    $promotePlan = Get-ToolkitPlan -Operation Promote -Version '1.2.3' -ReleaseDirectory $release
    Assert-That (-not $promotePlan.canRun -and @($promotePlan.blockers | Where-Object { $_ -like '*PilotVerified*' }).Count -eq 1) 'Promote requires explicit pilot verification'
    $promotePlan = Get-ToolkitPlan -Operation Promote -Version '1.2.3' -ReleaseDirectory $release -PilotVerified
    Assert-That $promotePlan.canRun 'Verified pilot passes local artifact preflight'
    $beforeHash = Get-ReleaseHash (Join-Path $release 'win-x64/bootstrap.zip')
    [IO.File]::AppendAllText((Join-Path $release 'win-x64/bootstrap.zip'), 'tamper')
    $tampered = Get-ToolkitPlan -Operation Upload -Version '1.2.3' -ReleaseDirectory $release
    Assert-That (-not $tampered.canRun -and ($tampered.blockers -join '') -match 'bootstrap') 'Tampered bootstrap blocked before upload'
    $metadata.bootstrapSha256.'win-x64' = Get-ReleaseHash (Join-Path $release 'win-x64/bootstrap.zip')
    [IO.File]::WriteAllText((Join-Path $release 'release.json'), ($metadata | ConvertTo-Json -Depth 5))
    $package = Join-Path $release 'win-x64/package.zip'
    [IO.File]::AppendAllText($package, 'tamper')
    $tampered = Get-ToolkitPlan -Operation Upload -Version '1.2.3' -ReleaseDirectory $release
    Assert-That (-not $tampered.canRun -and ($tampered.blockers -join '') -match 'Artifact') 'Tampered signed package blocked before upload'
    & $toolkit { $script:ToolkitTestPublished = '[{"tag_name":"v1.2.4","draft":false,"prerelease":true}]' }
    $oldVersion = Get-ToolkitPlan -Operation BuildUpload -Version '1.2.3' -SigningKeyPath $bundle.privateKeyPath -NotesPath (Join-Path (Get-ToolkitRepoRoot) 'README.md') -OutputRoot (Join-Path $temp 'future-build')
    Assert-That (@($oldVersion.blockers | Where-Object { $_ -like '*v1.2.4*' }).Count -eq 1) 'BuildUpload rejects older published version before build'
    & $toolkit { $script:ToolkitTestRemoteHead = 'b' * 40 }
    $remoteMismatch = Get-ToolkitPlan -Operation Upload -Version '1.2.3' -ReleaseDirectory $release
    Assert-That (@($remoteMismatch.blockers | Where-Object { $_ -like '*origin*HEAD*' }).Count -eq 1) 'Remote tag mismatch blocked before upload'
    $withdraw = Get-ToolkitPlan -Operation Withdraw -Version '1.2.3' -SigningKeyPath 'not-needed.pem'
    Assert-That ($withdraw.canRun -and $withdraw.operations[0] -like '*entire release*') 'Withdraw remains release-wide and independent of private keys'
    Write-Host "Đã đạt $passed kiểm tra Release Toolkit. Không build Native AOT hoặc gọi GitHub mutation."
}
finally {
    [Environment]::SetEnvironmentVariable('VISIONF_RELEASE_KEY_PASSWORD', $savedPassword, 'Process')
    Remove-ReleaseTempDirectory -Directory $temp -Parent $tempParent -Prefix 'visionf-toolkit-test-'
}
