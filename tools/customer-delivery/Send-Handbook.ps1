#requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$PdfPath,
    [Parameter(Mandatory)][uri]$WikiUrl,
    [Parameter(Mandatory)][string]$ReceiptPath,
    [string]$ChatId = '-5418523772',
    [switch]$ValidateOnly
)
$ErrorActionPreference = 'Stop'
$token = $env:VISIONF_TELEGRAM_BOT_TOKEN
if ([string]::IsNullOrWhiteSpace($token)) { throw 'Set VISIONF_TELEGRAM_BOT_TOKEN in the current process; never save it in the repository.' }
if ($WikiUrl.Scheme -ne 'https') { throw 'The released wiki must use HTTPS.' }
$pdf = Get-Item -LiteralPath $PdfPath
if ($pdf.Extension -ne '.pdf' -or $pdf.Length -le 0 -or $pdf.Length -gt 50MB) { throw 'A nonempty PDF of at most 50 MB is required.' }
$pdfStream = $pdf.OpenRead()
try {
    $signature = New-Object byte[] 5
    [void]$pdfStream.Read($signature, 0, 5)
    if ([Text.Encoding]::ASCII.GetString($signature) -ne '%PDF-') { throw 'Invalid PDF signature.' }
} finally { $pdfStream.Dispose() }
$sha = (Get-FileHash -LiteralPath $pdf.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
if (Test-Path -LiteralPath $ReceiptPath) {
    $previous = Get-Content -LiteralPath $ReceiptPath -Raw | ConvertFrom-Json
    if ($previous.status -eq 'sent' -and $previous.chatId -eq $ChatId -and $previous.sha256 -eq $sha) {
        $previous | ConvertTo-Json
        return
    }
    if ($previous.status -eq 'unknown') { throw 'Previous delivery outcome is unknown; reconcile the Telegram group before retrying.' }
}
$api = 'https://api.telegram.org/bot' + $token
try {
    $chat = Invoke-RestMethod -Method Post -Uri ($api + '/getChat') -Body @{ chat_id = $ChatId } -TimeoutSec 30
    if (-not $chat.ok -or [string]$chat.result.id -ne $ChatId) { throw 'Telegram target could not be verified.' }
} catch { throw ('Telegram target validation failed: ' + $_.Exception.GetType().Name) }
if ($ValidateOnly) {
    @{ validated = $true; chatId = $ChatId; bytes = $pdf.Length; sha256 = $sha } | ConvertTo-Json
    return
}
$receipt = [ordered]@{ status = 'unknown'; chatId = $ChatId; sha256 = $sha; bytes = $pdf.Length; wiki = $WikiUrl.AbsoluteUri; attemptedUtc = [DateTime]::UtcNow.ToString('o') }
$receiptParent = Split-Path -Parent ([IO.Path]::GetFullPath($ReceiptPath))
[void][IO.Directory]::CreateDirectory($receiptParent)
$receipt | ConvertTo-Json | Set-Content -LiteralPath $ReceiptPath -Encoding utf8
try {
    $caption = "VisionF / TanTienQR`nTài liệu dự án và hướng dẫn vận hành chi tiết.`nWiki khách hàng: $($WikiUrl.AbsoluteUri)`nMô phỏng dây chuyền: $($WikiUrl.AbsoluteUri.TrimEnd('/'))/simulator/`nMô phỏng dùng dữ liệu giả lập; thông số máy thực tế cần được xác nhận tại dây chuyền."
    $result = Invoke-RestMethod -Method Post -Uri ($api + '/sendDocument') -Form @{ chat_id = $ChatId; document = $pdf; caption = $caption } -TimeoutSec 120
    if (-not $result.ok -or [string]$result.result.chat.id -ne $ChatId -or -not $result.result.document.file_id -or $result.result.document.file_size -ne $pdf.Length) { throw 'Telegram returned no confirmed complete document delivery.' }
    $receipt.status = 'sent'
    $receipt.messageId = $result.result.message_id
    $receipt.telegramFileId = $result.result.document.file_id
    $receipt.sentUtc = [DateTime]::UtcNow.ToString('o')
    $receipt | ConvertTo-Json | Set-Content -LiteralPath $ReceiptPath -Encoding utf8
    $receipt | ConvertTo-Json
} catch {
    throw ('Delivery outcome is unknown. Check the Telegram group before retrying. Error type: ' + $_.Exception.GetType().Name)
}
