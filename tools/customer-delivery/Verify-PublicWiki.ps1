#requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][uri]$BaseUri,
    [Parameter(Mandatory)][string]$PdfPath,
    [Parameter(Mandatory)][string]$ReportPath
)
$ErrorActionPreference = 'Stop'
if ($BaseUri.Scheme -ne 'https') { throw 'Expected the HTTPS release URL.' }
$base = $BaseUri.AbsoluteUri.TrimEnd('/')
$checks = [Collections.Generic.List[object]]::new()
function Get-VerifiedPage([string]$Path, [int]$Expected = 200, [string]$Mime = '') {
    $response = Invoke-WebRequest -Uri ($base + $Path) -TimeoutSec 30 -SkipHttpErrorCheck
    if ([int]$response.StatusCode -ne $Expected) { throw "Unexpected HTTP status at $Path : $($response.StatusCode)" }
    if ($Mime -and [string]$response.Headers['Content-Type'] -notlike ($Mime + '*')) { throw "Unexpected content type at $Path" }
    $checks.Add(@{ path = $Path; status = [int]$response.StatusCode; contentType = [string]$response.Headers['Content-Type'] })
    return $response
}
$homeResponse = Get-VerifiedPage '/' 200 'text/html'
if ($homeResponse.Content -notmatch 'VisionF' -or $homeResponse.Content -notmatch 'lang="vi"') { throw 'Unexpected home document.' }
if (-not $homeResponse.Headers['Content-Security-Policy'] -or $homeResponse.Headers['X-Content-Type-Options'] -ne 'nosniff') { throw 'Missing released security headers.' }
$index = (Get-VerifiedPage '/assets/search-index.json' 200 'application/json').Content | ConvertFrom-Json
if (@($index).Count -lt 16) { throw 'Incomplete released article index.' }
foreach ($article in $index) {
    if ($article.id -notmatch '^[a-z0-9-]+$') { throw 'Invalid article identity.' }
    $page = Get-VerifiedPage ('/bai-viet/' + $article.id + '/') 200 'text/html'
    $decoded = [Net.WebUtility]::HtmlDecode([string]$page.Content)
    if ($page.Content -notmatch '<h1>' -or -not $decoded.Contains([string]$article.title)) { throw "Article mismatch: $($article.id)" }
}
[void](Get-VerifiedPage '/tim-kiem/?q=bo%20dem' 200 'text/html')
$simulation = Get-VerifiedPage '/simulator/' 200 'text/html'
if ($simulation.Content -notmatch 'engine.js' -or $simulation.Content -notmatch 'ui.js') { throw 'Missing simulator runtime.' }
foreach ($scriptPath in @('/simulator/engine.js', '/simulator/ui.js')) {
    $scriptResponse = Get-VerifiedPage $scriptPath
    if ([string]$scriptResponse.Headers['Content-Type'] -notmatch '^(text|application)/javascript') { throw "Unexpected script MIME at $scriptPath" }
}
$runtimeRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../customer-wiki/simulator'))
foreach ($runtimeName in @('index.html', 'engine.js', 'ui.js', 'simulator.css', 'tokens.css', 'base.css')) {
    $runtimeDownload = Join-Path ([IO.Path]::GetTempPath()) ('visionf-runtime-' + [Guid]::NewGuid().ToString('N'))
    try {
        $runtimeResponse = Invoke-WebRequest -Uri ($base + '/simulator/' + $runtimeName) -OutFile $runtimeDownload -PassThru -TimeoutSec 30
        $approvedHash = (Get-FileHash -LiteralPath (Join-Path $runtimeRoot $runtimeName) -Algorithm SHA256).Hash
        $downloadHash = (Get-FileHash -LiteralPath $runtimeDownload -Algorithm SHA256).Hash
        if ($approvedHash -ne $downloadHash) { throw "Released simulator differs from approved source: $runtimeName" }
        $checks.Add(@{ path = '/simulator/' + $runtimeName; status = [int]$runtimeResponse.StatusCode; sha256 = $downloadHash.ToLowerInvariant() })
    } finally {
        if (Test-Path -LiteralPath $runtimeDownload) { Remove-Item -LiteralPath $runtimeDownload }
    }
}
foreach ($privatePath in @('/appsettings.json', '/wrangler.jsonc', '/CONTEXT.md', '/simulator/tests/engine.test.cjs')) {
    [void](Get-VerifiedPage $privatePath 404)
}
$downloadPath = Join-Path ([IO.Path]::GetTempPath()) ('visionf-public-' + [Guid]::NewGuid().ToString('N') + '.pdf')
try {
    $response = Invoke-WebRequest -Uri ($base + '/downloads/VisionF-Huong-dan-van-hanh.pdf') -OutFile $downloadPath -PassThru -TimeoutSec 90
    $localHash = (Get-FileHash -LiteralPath $PdfPath -Algorithm SHA256).Hash
    $remoteHash = (Get-FileHash -LiteralPath $downloadPath -Algorithm SHA256).Hash
    if ($localHash -ne $remoteHash) { throw 'Released PDF bytes differ from the approved local PDF.' }
    $checks.Add(@{ path = '/downloads/VisionF-Huong-dan-van-hanh.pdf'; status = [int]$response.StatusCode; sha256 = $remoteHash.ToLowerInvariant(); bytes = (Get-Item -LiteralPath $downloadPath).Length })
} finally {
    if (Test-Path -LiteralPath $downloadPath) { Remove-Item -LiteralPath $downloadPath }
}
$report = @{ verifiedUtc = [DateTime]::UtcNow.ToString('o'); baseUrl = $base; articles = @($index).Count; passed = $checks.Count; checks = $checks }
[void][IO.Directory]::CreateDirectory((Split-Path -Parent ([IO.Path]::GetFullPath($ReportPath))))
$report | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $ReportPath -Encoding utf8
@{ baseUrl = $base; articles = @($index).Count; passed = $checks.Count; pdfSha256 = $remoteHash.ToLowerInvariant() } | ConvertTo-Json
