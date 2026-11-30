#Requires -Version 7.4
[CmdletBinding()]
param(
    [switch]$SmokeTest,
    [string]$ScreenshotPath
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if (-not $IsWindows) { throw 'Giao diện phát hành cần Windows và PowerShell 7.4+.' }
if ([Threading.Thread]::CurrentThread.ApartmentState -ne 'STA') {
    throw 'Chạy bằng start-release-tool.cmd hoặc pwsh -STA -File deploy/update/release-ui.ps1.'
}
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
[Windows.Forms.Application]::EnableVisualStyles()
$script:backendPath = Join-Path $PSScriptRoot 'release-tool.ps1'
$script:repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$script:worker = $null
$script:stdoutTask = $null
$script:stderrTask = $null
$script:currentAction = ''
$script:lastResult = $null
$script:lastLogPath = ''
$script:lastLogLength = -1L
$script:busy = $false
$script:smokeChecks = 0

$form = [Windows.Forms.Form]::new()
$form.Text = 'VisionF | Bộ công cụ phát hành'
$form.StartPosition = 'CenterScreen'
$workArea = [Windows.Forms.Screen]::PrimaryScreen.WorkingArea
$form.Size = [Drawing.Size]::new([Math]::Min(1080, $workArea.Width), [Math]::Min(890, $workArea.Height))
$form.MinimumSize = [Drawing.Size]::new(900, 700)
$form.Font = [Drawing.Font]::new('Segoe UI', 10)
$form.AutoScaleMode = 'Dpi'
$form.BackColor = [Drawing.Color]::FromArgb(246, 248, 250)
$layout = [Windows.Forms.TableLayoutPanel]::new()
$layout.Dock = 'Fill'
$layout.Padding = [Windows.Forms.Padding]::new(22, 15, 22, 15)
$layout.ColumnCount = 1
$layout.RowCount = 6
@('Absolute,48','Absolute,44','Absolute,365','Absolute,48','Percent,100','Absolute,35') | ForEach-Object {
    $parts = $_.Split(',')
    $layout.RowStyles.Add([Windows.Forms.RowStyle]::new([Windows.Forms.SizeType]$parts[0], [single]$parts[1])) | Out-Null
}
$form.Controls.Add($layout)
$title = [Windows.Forms.Label]::new()
$title.Text = 'Phát hành phiên bản VisionF'
$title.Font = [Drawing.Font]::new('Segoe UI', 19, [Drawing.FontStyle]::Bold)
$title.AutoSize = $true
$layout.Controls.Add($title, 0, 0)
$status = [Windows.Forms.Label]::new()
$status.Dock = 'Fill'
$status.Text = 'Chọn phiên bản, khóa ký và ghi chú. Upload luôn công bố vào kênh pilot.'
$status.ForeColor = [Drawing.Color]::FromArgb(45, 65, 85)
$status.AutoEllipsis = $true
$layout.Controls.Add($status, 0, 1)
$fields = [Windows.Forms.TableLayoutPanel]::new()
$fields.Dock = 'Fill'
$fields.ColumnCount = 3
$fields.ColumnStyles.Add([Windows.Forms.ColumnStyle]::new('Absolute', 166)) | Out-Null
$fields.ColumnStyles.Add([Windows.Forms.ColumnStyle]::new('Percent', 100)) | Out-Null
$fields.ColumnStyles.Add([Windows.Forms.ColumnStyle]::new('Absolute', 128)) | Out-Null
$fields.RowCount = 10
for ($i = 0; $i -lt 10; $i++) { $fields.RowStyles.Add([Windows.Forms.RowStyle]::new('Absolute', 35)) | Out-Null }
$layout.Controls.Add($fields, 0, 2)

function New-FieldLabel([string]$Text, [int]$Row) {
    $label = [Windows.Forms.Label]::new()
    $label.Text = $Text
    $label.Dock = 'Fill'
    $label.TextAlign = 'MiddleLeft'
    $fields.Controls.Add($label, 0, $Row)
}
function New-TextField([int]$Row) {
    $control = [Windows.Forms.TextBox]::new()
    $control.Dock = 'Fill'
    $control.Margin = [Windows.Forms.Padding]::new(3, 4, 8, 4)
    $fields.Controls.Add($control, 1, $Row)
    return $control
}
function New-Button([string]$Text) {
    $button = [Windows.Forms.Button]::new()
    $button.Text = $Text
    $button.AutoSize = $true
    $button.Height = 32
    $button.MinimumSize = [Drawing.Size]::new(112, 32)
    $button.Margin = [Windows.Forms.Padding]::new(0, 2, 8, 2)
    return $button
}
New-FieldLabel 'Phiên bản (X.Y.Z)' 0
$version = [Windows.Forms.ComboBox]::new()
$version.DropDownStyle = 'DropDown'
$version.Dock = 'Fill'
$version.Margin = [Windows.Forms.Padding]::new(3, 4, 8, 4)
$fields.Controls.Add($version, 1, 0)
$refresh = New-Button 'Đọc trạng thái'
$fields.Controls.Add($refresh, 2, 0)
New-FieldLabel 'Khóa ký riêng' 1
$keyPath = New-TextField 1
$keyPick = New-Button 'Chọn khóa…'
$fields.Controls.Add($keyPick, 2, 1)
New-FieldLabel 'Mật khẩu khóa' 2
$password = New-TextField 2
$password.UseSystemPasswordChar = $true
$password.PlaceholderText = 'Để trống nếu PEM chưa mã hóa; tạo/sao lưu cần ít nhất 16 ký tự'
$keyInfo = New-Button 'Kiểm tra khóa'
$fields.Controls.Add($keyInfo, 2, 2)
New-FieldLabel 'Ghi chú phát hành' 3
$notesPath = New-TextField 3
$notesPick = New-Button 'Chọn ghi chú…'
$fields.Controls.Add($notesPick, 2, 3)
New-FieldLabel 'Gốc thư mục build' 4
$outputRoot = New-TextField 4
$outputRoot.Text = Join-Path $script:repoRoot 'publish/updates'
$outputPick = New-Button 'Chọn thư mục…'
$fields.Controls.Add($outputPick, 2, 4)
New-FieldLabel 'Bộ release có sẵn' 5
$releaseDirectory = New-TextField 5
$releaseDirectory.PlaceholderText = 'Tự tính từ gốc thư mục build/phiên bản; dùng khi Upload/Promote'
$releasePick = New-Button 'Chọn release…'
$fields.Controls.Add($releasePick, 2, 5)
New-FieldLabel 'Nền tảng' 6
$platforms = [Windows.Forms.FlowLayoutPanel]::new()
$platforms.Dock = 'Fill'
$windowsRid = [Windows.Forms.CheckBox]::new()
$windowsRid.Text = 'Windows x64'
$windowsRid.Checked = $true
$windowsRid.AutoSize = $true
$windowsRid.Margin = [Windows.Forms.Padding]::new(3, 6, 20, 0)
$linuxRid = [Windows.Forms.CheckBox]::new()
$linuxRid.Text = 'Linux x64 (Docker)'
$linuxRid.AutoSize = $true
$linuxRid.Margin = [Windows.Forms.Padding]::new(3, 6, 3, 0)
$platforms.Controls.AddRange(@($windowsRid, $linuxRid))
$fields.Controls.Add($platforms, 1, 6)
$fields.SetColumnSpan($platforms, 2)
New-FieldLabel 'Bộ cài Windows' 7
$installer = [Windows.Forms.CheckBox]::new()
$installer.Text = 'Tạo thêm setup.exe (cần Inno Setup)'
$installer.AutoSize = $true
$installer.Margin = [Windows.Forms.Padding]::new(3, 6, 3, 0)
$fields.Controls.Add($installer, 1, 7)
$fields.SetColumnSpan($installer, 2)
New-FieldLabel 'Thao tác' 8
$operation = [Windows.Forms.ComboBox]::new()
$operation.DropDownStyle = 'DropDownList'
$operation.Dock = 'Fill'
$operation.DisplayMember = 'Label'
$operation.ValueMember = 'Action'
$operation.Items.AddRange(@(
    [pscustomobject]@{ Label = 'Build và ký'; Action = 'Build' },
    [pscustomobject]@{ Label = 'Build, ký và tải lên pilot'; Action = 'BuildUpload' },
    [pscustomobject]@{ Label = 'Tải bộ release có sẵn lên pilot'; Action = 'Upload' },
    [pscustomobject]@{ Label = 'Chuyển pilot sang stable'; Action = 'Promote' },
    [pscustomobject]@{ Label = 'Rút bản phát hành (toàn bộ release)'; Action = 'Withdraw' }
))
$operation.SelectedIndex = 0
$fields.Controls.Add($operation, 1, 8)
$fields.SetColumnSpan($operation, 2)
New-FieldLabel 'Xác nhận thử nghiệm' 9
$pilotVerified = [Windows.Forms.CheckBox]::new()
$pilotVerified.Text = 'Đã thử pilot và xác nhận đủ điều kiện chuyển stable'
$pilotVerified.AutoSize = $true
$pilotVerified.Margin = [Windows.Forms.Padding]::new(3, 6, 3, 0)
$fields.Controls.Add($pilotVerified, 1, 9)
$fields.SetColumnSpan($pilotVerified, 2)
$actions = [Windows.Forms.FlowLayoutPanel]::new()
$actions.Dock = 'Fill'
$plan = New-Button 'Kiểm tra kế hoạch'
$run = New-Button 'Thực hiện'
$run.BackColor = [Drawing.Color]::FromArgb(25, 85, 145)
$run.ForeColor = [Drawing.Color]::White
$newKey = New-Button 'Tạo / sao lưu khóa…'
$openOutput = New-Button 'Mở đầu ra'
$openLog = New-Button 'Mở log'
$actions.Controls.AddRange(@($plan, $run, $newKey, $openOutput, $openLog))
$layout.Controls.Add($actions, 0, 3)
$log = [Windows.Forms.RichTextBox]::new()
$log.Dock = 'Fill'
$log.ReadOnly = $true
$log.BackColor = [Drawing.Color]::White
$log.Font = [Drawing.Font]::new('Consolas', 10)
$log.WordWrap = $true
$log.DetectUrls = $false
$layout.Controls.Add($log, 0, 4)
$footer = [Windows.Forms.Label]::new()
$footer.Dock = 'Fill'
$footer.TextAlign = 'MiddleLeft'
$footer.Text = 'Khóa phải khớp fingerprint trên máy đang cài. Dùng khóa mới cần cài lại bootstrap; không tự đổi khóa giữa các bản.'
$footer.ForeColor = [Drawing.Color]::FromArgb(125, 75, 20)
$footer.AutoEllipsis = $true
$layout.Controls.Add($footer, 0, 5)
$tooltip = [Windows.Forms.ToolTip]::new()
$tooltip.SetToolTip($password, 'Mật khẩu chỉ truyền qua môi trường của tiến trình con, không ghi vào lệnh hay lưu trên giao diện.')
$tooltip.SetToolTip($newKey, 'Sao lưu khóa đang chọn để giữ khả năng cập nhật các máy hiện có. Khóa mới đòi hỏi cài lại bootstrap.')
$tooltip.SetToolTip($releaseDirectory, 'Đường dẫn chứa release.json và các thư mục RID. Để trống sẽ dùng gốc build/phiên bản.')

function Set-Busy([bool]$Value) {
    $script:busy = $Value
    $fields.Enabled = -not $Value
    $plan.Enabled = -not $Value
    $run.Enabled = -not $Value
    $newKey.Enabled = -not $Value
    $form.UseWaitCursor = $Value
}
function Show-Failure([string]$Message) {
    $status.Text = $Message
    $status.ForeColor = [Drawing.Color]::Firebrick
    $log.AppendText("`r`nLỖI: $Message`r`n")
}
function Select-File([string]$Filter, [Windows.Forms.TextBox]$Target) {
    $dialog = [Windows.Forms.OpenFileDialog]::new()
    try {
        $dialog.Filter = $Filter
        $dialog.CheckFileExists = $true
        if ($Target.Text -and [IO.File]::Exists($Target.Text)) { $dialog.FileName = $Target.Text }
        if ($dialog.ShowDialog($form) -eq 'OK') { $Target.Text = $dialog.FileName }
    }
    finally { $dialog.Dispose() }
}
function Select-Folder([string]$Description, [Windows.Forms.TextBox]$Target) {
    $dialog = [Windows.Forms.FolderBrowserDialog]::new()
    try {
        $dialog.Description = $Description
        $dialog.UseDescriptionForTitle = $true
        if ([IO.Directory]::Exists($Target.Text)) { $dialog.SelectedPath = $Target.Text }
        if ($dialog.ShowDialog($form) -eq 'OK') { $Target.Text = $dialog.SelectedPath }
    }
    finally { $dialog.Dispose() }
}
function Get-ReleaseArguments([string]$Action) {
    $values = [ordered]@{ Action = $Action }
    if ($Action -in @('Status')) { return $values }
    $effectiveAction = if ($Action -eq 'Plan') { [string]$operation.SelectedItem.Action } else { $Action }
    if ($effectiveAction -in @('Build', 'BuildUpload', 'KeyInfo') -and $keyPath.Text.Trim()) { $values.SigningKeyPath = $keyPath.Text.Trim() }
    if ($Action -eq 'KeyInfo') { return $values }
    if ($Action -eq 'Plan') { $values.Operation = $effectiveAction }
    $values.Version = $version.Text.Trim()
    if ($notesPath.Text.Trim()) { $values.NotesPath = $notesPath.Text.Trim() }
    $values.OutputRoot = $outputRoot.Text.Trim()
    if ($releaseDirectory.Text.Trim()) { $values.ReleaseDirectory = $releaseDirectory.Text.Trim() }
    $rids = @()
    if ($windowsRid.Checked) { $rids += 'win-x64' }
    if ($linuxRid.Checked) { $rids += 'linux-x64' }
    if ($rids.Count -eq 0) { throw 'Chọn ít nhất một nền tảng.' }
    $values.RuntimeIdentifiers = $rids -join ','
    if ($installer.Checked -and $effectiveAction -in @('Build', 'BuildUpload')) { $values.IncludeInstaller = $true }
    if ($pilotVerified.Checked -and $effectiveAction -eq 'Promote') { $values.PilotVerified = $true }
    return $values
}
function Get-KeyBundleArguments([string]$ParentDirectory, [string]$SourcePath) {
    $bundleName = 'visionf-key-' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + [Guid]::NewGuid().ToString('N').Substring(0, 8)
    $values = [ordered]@{ Action = 'NewKey'; KeyDirectory = (Join-Path $ParentDirectory $bundleName) }
    if ($SourcePath) { $values.SourceSigningKeyPath = $SourcePath }
    return $values
}
function New-BackendProcessInfo([System.Collections.IDictionary]$Values, [string]$PasswordValue) {
    $info = [Diagnostics.ProcessStartInfo]::new()
    $info.FileName = Join-Path $PSHOME 'pwsh.exe'
    $info.WorkingDirectory = $script:repoRoot
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    $info.StandardOutputEncoding = [Text.UTF8Encoding]::new($false)
    $info.StandardErrorEncoding = [Text.UTF8Encoding]::new($false)
    foreach ($arg in @('-NoLogo', '-NoProfile', '-NonInteractive', '-File', $script:backendPath, '-Json')) {
        $info.ArgumentList.Add($arg)
    }
    foreach ($entry in $Values.GetEnumerator()) {
        if ($entry.Value -is [bool]) {
            if ($entry.Value) { $info.ArgumentList.Add('-' + $entry.Key) }
        }
        else {
            $info.ArgumentList.Add('-' + $entry.Key)
            $info.ArgumentList.Add([string]$entry.Value)
        }
    }
    # Never put the password in arguments, controls persisted to disk, or logs.
    if ($PasswordValue) { $info.Environment['VISIONF_RELEASE_KEY_PASSWORD'] = $PasswordValue }
    else { $null = $info.Environment.Remove('VISIONF_RELEASE_KEY_PASSWORD') }
    return $info
}
function Start-Backend([System.Collections.IDictionary]$Values) {
    if ($script:busy) { return }
    if (-not [IO.File]::Exists($script:backendPath)) { throw 'Không tìm thấy release-tool.ps1 cạnh giao diện.' }
    $script:lastLogPath = ''
    if ($Values.Action -in @('Build', 'BuildUpload', 'Upload', 'Promote', 'Withdraw')) {
        $logDirectory = Join-Path $script:repoRoot 'publish/release-tool-logs'
        $null = [IO.Directory]::CreateDirectory($logDirectory)
        $script:lastLogPath = Join-Path $logDirectory ('ui-' + [Guid]::NewGuid().ToString('N') + '.log')
        $Values.LogPath = $script:lastLogPath
    }
    $childPassword = if ($Values.Action -in @('Build', 'BuildUpload', 'NewKey', 'KeyInfo', 'Plan')) { $password.Text } else { '' }
    $info = New-BackendProcessInfo $Values $childPassword
    $childPassword = $null
    $script:lastResult = $null
    $script:lastLogLength = -1L
    $script:currentAction = [string]$Values.Action
    $script:startedAt = [DateTime]::UtcNow
    $log.Clear()
    $log.AppendText("Đang chạy $($script:currentAction). Chờ backend kiểm tra đầu vào…`r`n")
    Set-Busy $true
    $status.Text = "Đang chạy $($script:currentAction)…"
    $status.ForeColor = [Drawing.Color]::FromArgb(25, 85, 145)
    try {
        $script:worker = [Diagnostics.Process]::new()
        $script:worker.StartInfo = $info
        $null = $script:worker.Start()
        $script:stdoutTask = $script:worker.StandardOutput.ReadToEndAsync()
        $script:stderrTask = $script:worker.StandardError.ReadToEndAsync()
        $timer.Start()
    }
    catch {
        if ($script:worker) { $script:worker.Dispose(); $script:worker = $null }
        Set-Busy $false
        throw
    }
}
function Complete-Backend {
    $timer.Stop()
    try {
        $script:worker.WaitForExit()
        $stdout = $script:stdoutTask.GetAwaiter().GetResult()
        $stderr = $script:stderrTask.GetAwaiter().GetResult()
        $exitCode = $script:worker.ExitCode
        try { $result = ConvertFrom-Json -InputObject $stdout -AsHashtable -ErrorAction Stop }
        catch { throw "Backend trả kết quả JSON không hợp lệ (exit $exitCode). Xem CLI để chẩn đoán; không sử dụng đầu ra chưa xác minh." }
        if ($result -isnot [System.Collections.IDictionary] -or -not $result.Contains('success') -or
            -not $result.Contains('action') -or [string]$result.action -cne $script:currentAction) {
            throw 'Kết quả backend không đúng action hoặc thiếu trường success.'
        }
        $script:lastResult = $result
        if ($result.Contains('logPath') -and $result.logPath) { $script:lastLogPath = [string]$result.logPath }
        $log.Clear()
        if ($script:lastLogPath -and [IO.File]::Exists($script:lastLogPath)) {
            $log.AppendText([IO.File]::ReadAllText($script:lastLogPath))
            $log.AppendText("`r`n")
        }
        $log.AppendText(($result | ConvertTo-Json -Depth 12))
        if ($stderr) { $log.AppendText("`r`nThông báo tiến trình: $stderr") }
        if ($exitCode -ne 0 -or $result.success -ne $true) {
            $failure = if ($result.Contains('error') -and $result.error) { [string]$result.error } else { "Backend thất bại (exit $exitCode)." }
            Show-Failure $failure
            return
        }
        $status.ForeColor = [Drawing.Color]::FromArgb(25, 100, 60)
        if ($script:currentAction -eq 'Status' -and $result.data) {
            $data = $result.data
            $previous = $version.Text
            $version.Items.Clear()
            if ($data.Contains('tags')) {
                foreach ($tag in @($data.tags)) {
                    $value = ([string]$tag) -replace '^v', ''
                    if ($value) { $null = $version.Items.Add($value) }
                }
            }
            if ($previous) { $version.Text = $previous }
            elseif ($data.Contains('suggestedVersion')) { $version.Text = [string]$data.suggestedVersion }
            if (-not $keyPath.Text -and $data.Contains('defaultSigningKeyPath')) { $keyPath.Text = [string]$data.defaultSigningKeyPath }
            $dirtyText = if ($data.Contains('dirty') -and $data.dirty) { 'Có thay đổi chưa commit; cần hoàn tất trước khi build release.' } else { 'Source sạch.' }
            $status.Text = 'Đã đọc trạng thái. ' + $dirtyText
            if ($data.Contains('dirty') -and $data.dirty) { $status.ForeColor = [Drawing.Color]::FromArgb(145, 85, 15) }
        }
        elseif ($script:currentAction -eq 'NewKey') {
            $data = $result.data
            if ($data -and $data.Contains('privateKeyPath')) { $keyPath.Text = [string]$data.privateKeyPath }
            $status.Text = 'Đã tạo bộ khóa ngoài repo. Sao lưu khóa, mật khẩu và fingerprint ở nơi an toàn.'
        }
        elseif ($script:currentAction -eq 'Plan') {
            if ($result.data.canRun) { $status.Text = 'Kế hoạch hợp lệ. Có thể thực hiện thao tác đã chọn.' }
            else {
                $status.Text = 'Chưa thể thực hiện: ' + @($result.data.blockers).Count + ' điều kiện cần xử lý. Xem blockers ở dưới.'
                $status.ForeColor = [Drawing.Color]::FromArgb(145, 85, 15)
            }
        }
        else { $status.Text = "Đã hoàn tất $($script:currentAction). Xem bằng chứng và đường dẫn ở dưới." }
    }
    catch { Show-Failure $_.Exception.Message }
    finally {
        $script:worker.Dispose()
        $script:worker = $null
        $script:stdoutTask = $null
        $script:stderrTask = $null
        Set-Busy $false
    }
}
$timer = [Windows.Forms.Timer]::new()
$timer.Interval = 300
$script:startedAt = [DateTime]::UtcNow
$timer.Add_Tick({
    if ($script:busy -and $script:lastLogPath -and [IO.File]::Exists($script:lastLogPath)) {
        try {
            $file = [IO.FileInfo]::new($script:lastLogPath)
            if ($file.Length -ne $script:lastLogLength) {
                $stream = [IO.FileStream]::new($script:lastLogPath, 'Open', 'Read', 'ReadWrite')
                try {
                    if ($stream.Length -gt 65536) { $null = $stream.Seek(-65536, 'End') }
                    $reader = [IO.StreamReader]::new($stream, [Text.Encoding]::UTF8)
                    try { $log.Text = $reader.ReadToEnd() } finally { $reader.Dispose() }
                }
                finally { $stream.Dispose() }
                $script:lastLogLength = $file.Length
                $log.SelectionStart = $log.TextLength
                $log.ScrollToCaret()
            }
        } catch { } # Backend may be opening/closing the log between timer ticks.
    }
    if ($script:busy) {
        $elapsed = [DateTime]::UtcNow - $script:startedAt
        $status.Text = ('Đang chạy {0}… {1:mm\:ss}. Có thể mất vài phút khi build Native AOT.' -f $script:currentAction, $elapsed)
    }
    if ($script:worker -and $script:worker.HasExited -and $script:stdoutTask.IsCompleted -and $script:stderrTask.IsCompleted) {
        Complete-Backend
    }
})
$keyPick.Add_Click({ try { Select-File 'Khóa PEM (*.pem;*.key)|*.pem;*.key|Mọi tệp (*.*)|*.*' $keyPath } catch { Show-Failure $_.Exception.Message } })
$notesPick.Add_Click({ try { Select-File 'Ghi chú (*.md;*.txt)|*.md;*.txt|Mọi tệp (*.*)|*.*' $notesPath } catch { Show-Failure $_.Exception.Message } })
$outputPick.Add_Click({ try { Select-Folder 'Chọn gốc thư mục build' $outputRoot } catch { Show-Failure $_.Exception.Message } })
$releasePick.Add_Click({ try { Select-Folder 'Chọn thư mục chứa release.json' $releaseDirectory } catch { Show-Failure $_.Exception.Message } })
$refresh.Add_Click({ try { Start-Backend (Get-ReleaseArguments 'Status') } catch { Show-Failure $_.Exception.Message } })
$keyInfo.Add_Click({ try { Start-Backend (Get-ReleaseArguments 'KeyInfo') } catch { Show-Failure $_.Exception.Message } })
$plan.Add_Click({ try { Start-Backend (Get-ReleaseArguments 'Plan') } catch { Show-Failure $_.Exception.Message } })
$run.Add_Click({
    try {
        $action = [string]$operation.SelectedItem.Action
        if ($action -eq 'Withdraw' -and [Windows.Forms.MessageBox]::Show($form,
            "Rút toàn bộ release v$($version.Text), gồm mọi nền tảng? Tag và asset được giữ lại.", 'Xác nhận rút bản', 'YesNo', 'Warning') -ne 'Yes') { return }
        Start-Backend (Get-ReleaseArguments $action)
    }
    catch { Show-Failure $_.Exception.Message }
})
$newKey.Add_Click({
    try {
        if ($password.Text.Length -lt 16) { throw 'Nhập mật khẩu ít nhất 16 ký tự trước khi tạo hoặc sao lưu khóa mã hóa.' }
        $source = $keyPath.Text.Trim()
        $question = if ($source) {
            "Sao lưu khóa đang chọn thành PEM mã hóa, giữ nguyên fingerprint?`r`n`r`n$source`r`n`r`nMật khẩu ở trên phải mở được khóa nguồn nếu nguồn đã mã hóa. Chọn No để hủy."
        } else {
            'Tạo khóa RSA mới? Các máy hiện có dùng khóa khác cần cài lại bootstrap. Để sao lưu khóa hiện có, hủy và chọn khóa đó trước.'
        }
        if ([Windows.Forms.MessageBox]::Show($form, $question, 'Bộ khóa phát hành', 'YesNo', 'Warning') -ne 'Yes') { return }
        $folder = [Windows.Forms.FolderBrowserDialog]::new()
        try {
            $folder.Description = 'Chọn thư mục cha ngoài repo; công cụ sẽ tạo thư mục bộ khóa mới ở trong đó'
            $folder.UseDescriptionForTitle = $true
            if ($folder.ShowDialog($form) -ne 'OK') { return }
            Start-Backend (Get-KeyBundleArguments $folder.SelectedPath $source)
        }
        finally { $folder.Dispose() }
    }
    catch { Show-Failure $_.Exception.Message }
})
$openOutput.Add_Click({
    try {
        $path = $releaseDirectory.Text.Trim()
        if (-not $path) {
            $path = $outputRoot.Text.Trim()
            if ($version.Text.Trim()) { $path = Join-Path $path $version.Text.Trim() }
        }
        if (-not [IO.Directory]::Exists($path)) { throw 'Thư mục đầu ra chưa tồn tại.' }
        $info = [Diagnostics.ProcessStartInfo]::new()
        $info.FileName = [IO.Path]::GetFullPath($path)
        $info.UseShellExecute = $true
        $null = [Diagnostics.Process]::Start($info)
    }
    catch { Show-Failure $_.Exception.Message }
})
$openLog.Add_Click({
    try {
        if (-not $script:lastLogPath -or -not [IO.File]::Exists($script:lastLogPath)) { throw 'Chưa có tệp log từ backend.' }
        $info = [Diagnostics.ProcessStartInfo]::new()
        $info.FileName = 'notepad.exe'
        $info.ArgumentList.Add($script:lastLogPath)
        $info.UseShellExecute = $false
        $null = [Diagnostics.Process]::Start($info)
    }
    catch { Show-Failure $_.Exception.Message }
})
$form.Add_FormClosing({
    param($sender, $eventArgs)
    if ($script:busy) {
        $eventArgs.Cancel = $true
        $status.Text = 'Thao tác đang chạy. Chờ kết quả trước khi đóng để không ngắt build/upload.'
    }
})
$form.Add_FormClosed({
    $timer.Stop()
    $timer.Dispose()
    $password.Clear()
    $tooltip.Dispose()
})

function Assert-Smoke([bool]$Condition, [string]$Message) {
    if (-not $Condition) { throw "UI smoke: $Message" }
    $script:smokeChecks++
}
function Wait-SmokeBackend {
    $deadline = [DateTime]::UtcNow.AddSeconds(35)
    while ($script:busy -and [DateTime]::UtcNow -lt $deadline) {
        [Windows.Forms.Application]::DoEvents()
        Start-Sleep -Milliseconds 50
    }
    Assert-Smoke (-not $script:busy) 'Tiến trình backend kết thúc trong 35 giây'
}
if ($SmokeTest) {
    $smokeParent = [IO.Path]::GetTempPath().TrimEnd([IO.Path]::DirectorySeparatorChar)
    $smokeDirectory = Join-Path $smokeParent ('visionf-ui-smoke-' + [Guid]::NewGuid().ToString('N'))
    $null = [IO.Directory]::CreateDirectory($smokeDirectory)
    try {
        $form.Show()
        [Windows.Forms.Application]::DoEvents()
        Assert-Smoke ($operation.Items.Count -eq 5) 'Đủ năm thao tác phát hành'
        Assert-Smoke ($windowsRid.Checked -and -not $linuxRid.Checked) 'Mặc định chỉ Windows'
        Assert-Smoke ($password.UseSystemPasswordChar) 'Mật khẩu được che'
        $version.Text = '1.2.3'
        $password.Text = 'ui-smoke-password-ONLY'
        $linuxRid.Checked = $true
        $arguments = Get-ReleaseArguments 'BuildUpload'
        Assert-Smoke ($arguments.RuntimeIdentifiers -ceq 'win-x64,linux-x64') 'RID truyền một token an toàn'
        $info = New-BackendProcessInfo $arguments $password.Text
        Assert-Smoke (-not (($info.ArgumentList -join ' ').Contains($password.Text))) 'Không có mật khẩu trong dòng lệnh'
        Assert-Smoke ($info.Environment['VISIONF_RELEASE_KEY_PASSWORD'] -ceq $password.Text) 'Mật khẩu chỉ trong môi trường con'
        Assert-Smoke ($info.UseShellExecute -eq $false -and $info.RedirectStandardOutput -and $info.RedirectStandardError) 'Không qua shell và đọc cả hai luồng'
        $emptyInfo = New-BackendProcessInfo $arguments ''
        Assert-Smoke (-not $emptyInfo.Environment.ContainsKey('VISIONF_RELEASE_KEY_PASSWORD')) 'Không dùng mật khẩu môi trường thừa kế ngoài ý muốn'
        Set-Busy $true
        Assert-Smoke (-not $fields.Enabled -and -not $run.Enabled -and -not $newKey.Enabled) 'Khóa thao tác khi đang chạy'
        Set-Busy $false
        Assert-Smoke ($fields.Enabled -and $run.Enabled -and $newKey.Enabled) 'Mở lại thao tác sau khi xong'
        $password.Clear()
        $linuxRid.Checked = $false
        Start-Backend (Get-ReleaseArguments 'Status')
        Wait-SmokeBackend
        Assert-Smoke ($null -ne $script:lastResult -and $script:lastResult.success -eq $true) 'Status JSON qua tiến trình thực'
        Assert-Smoke ($null -eq $script:worker) 'Giải phóng tiến trình đã hoàn tất'
        $normalSize = $form.Size
        $form.Size = $form.MinimumSize
        [Windows.Forms.Application]::DoEvents()
        Assert-Smoke ($log.Height -ge 70 -and $footer.Visible -and $run.Visible -and $footer.Bottom -le $layout.ClientSize.Height) 'Log, cảnh báo trust và nút chạy còn hiển thị ở kích thước tối thiểu'
        $form.Size = $normalSize
        [Windows.Forms.Application]::DoEvents()
        $sourceKeyPath = Join-Path $smokeDirectory 'source.pem'
        $sourceKey = [Security.Cryptography.RSA]::Create(3072)
        try {
            [IO.File]::WriteAllText($sourceKeyPath, $sourceKey.ExportPkcs8PrivateKeyPem())
            $sourceFingerprint = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($sourceKey.ExportSubjectPublicKeyInfo())).ToLowerInvariant()
        } finally { $sourceKey.Dispose() }
        $password.Text = 'ui-smoke-password-ONLY'
        $keyArguments = Get-KeyBundleArguments $smokeDirectory $sourceKeyPath
        Assert-Smoke ([IO.Directory]::Exists($smokeDirectory) -and -not [IO.Directory]::Exists($keyArguments.KeyDirectory)) 'Chọn cha đã có nhưng tạo thư mục con mới'
        Start-Backend $keyArguments
        Wait-SmokeBackend
        Assert-Smoke ($script:lastResult.success -eq $true) 'NewKey qua tiến trình thực thành công'
        Assert-Smoke ($script:lastResult.data.fingerprintSha256 -ceq $sourceFingerprint) 'Sao lưu giữ fingerprint của khóa nguồn'
        Assert-Smoke ([IO.File]::Exists($keyPath.Text)) 'UI chọn lại PEM mã hóa vừa tạo'
        Start-Backend (Get-ReleaseArguments 'KeyInfo')
        Wait-SmokeBackend
        Assert-Smoke ($script:lastResult.success -eq $true -and $script:lastResult.data.hasPrivateKey) 'Đọc được PEM mã hóa với mật khẩu môi trường'
        $notesPath.Text = Join-Path $smokeDirectory 'notes.md'
        [IO.File]::WriteAllText($notesPath.Text, 'UI smoke only; not a release.')
        $linuxRid.Checked = $true
        Start-Backend (Get-ReleaseArguments 'Plan')
        Wait-SmokeBackend
        Assert-Smoke ($script:lastResult.success -eq $true -and $script:lastResult.data.operation -ceq 'Build') 'Plan kiểm đúng thao tác đang chọn'
        Assert-Smoke (($script:lastResult.data.runtimeIdentifiers -join ',') -ceq 'win-x64,linux-x64') 'Cả hai RID bind đúng qua pwsh -File thực'
        $installer.Checked = $true
        foreach ($readAction in @('Upload', 'Promote', 'Withdraw')) {
            $readArguments = Get-ReleaseArguments $readAction
            Assert-Smoke (-not $readArguments.Contains('IncludeInstaller') -and -not $readArguments.Contains('SigningKeyPath')) "Không đòi compiler/private key cho $readAction"
        }
        $password.Text = 'ui-wrong-password-ONLY'
        Start-Backend (Get-ReleaseArguments 'KeyInfo')
        Wait-SmokeBackend
        Assert-Smoke ($script:lastResult.success -eq $false -and $fields.Enabled -and $run.Enabled) 'Lỗi khóa mở lại thao tác và không báo thành công'
        $password.Clear()
        $keyPath.Clear()
        $notesPath.Clear()
        $linuxRid.Checked = $false
        $installer.Checked = $false
        Start-Backend (Get-ReleaseArguments 'Status')
        Wait-SmokeBackend
        Assert-Smoke ($script:lastResult.success -eq $true) 'Phục hồi được sau thao tác lỗi'
        if ($ScreenshotPath) {
            $path = [IO.Path]::GetFullPath($ScreenshotPath)
            $null = [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path))
            $bitmap = [Drawing.Bitmap]::new($form.Width, $form.Height)
            try {
                [Windows.Forms.Application]::DoEvents()
                $form.DrawToBitmap($bitmap, [Drawing.Rectangle]::new(0, 0, $form.Width, $form.Height))
                $bitmap.Save($path, [Drawing.Imaging.ImageFormat]::Png)
            }
            finally { $bitmap.Dispose() }
        }
        [ordered]@{ success = $true; assertions = $script:smokeChecks; screenshot = $ScreenshotPath } | ConvertTo-Json -Compress
    }
    finally {
        if ($script:busy -and $script:worker) {
            # Smoke uses read-only Status only. Do not terminate a real release process.
            if ($script:currentAction -eq 'Status') { $script:worker.Kill($true); $script:worker.WaitForExit(); Set-Busy $false }
        }
        $form.Close()
        $form.Dispose()
        $resolvedSmoke = [IO.Path]::GetFullPath($smokeDirectory)
        if ([IO.Path]::GetDirectoryName($resolvedSmoke) -ceq $smokeParent -and [IO.Path]::GetFileName($resolvedSmoke).StartsWith('visionf-ui-smoke-', [StringComparison]::Ordinal)) {
            Remove-Item -LiteralPath $resolvedSmoke -Recurse -Force
        }
    }
    return
}
$form.Add_Shown({ try { Start-Backend (Get-ReleaseArguments 'Status') } catch { Show-Failure $_.Exception.Message } })
try { $null = $form.ShowDialog() }
finally { $password.Clear(); $form.Dispose() }
