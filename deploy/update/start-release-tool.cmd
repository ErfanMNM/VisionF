@echo off
setlocal
set "VISIONF_PWSH="
for /f "delims=" %%P in ('where pwsh.exe 2^>nul') do if not defined VISIONF_PWSH set "VISIONF_PWSH=%%P"
if not defined VISIONF_PWSH if exist "%ProgramFiles%\PowerShell\7\pwsh.exe" set "VISIONF_PWSH=%ProgramFiles%\PowerShell\7\pwsh.exe"
if not defined VISIONF_PWSH for /f "usebackq delims=" %%P in (`powershell.exe -NoLogo -NoProfile -NonInteractive -Command "Get-AppxPackage -Name 'OpenAI.CodexPrimaryRuntime*' -ErrorAction SilentlyContinue | Sort-Object Version -Descending | ForEach-Object { Join-Path $_.InstallLocation 'dependencies\native\powershell\pwsh.exe' }" 2^>nul`) do if not defined VISIONF_PWSH if exist "%%P" set "VISIONF_PWSH=%%P"
if not defined VISIONF_PWSH (
  echo Can cai PowerShell 7.4 tro len de chay bo cong cu phat hanh VisionF.
  pause
  exit /b 1
)
"%VISIONF_PWSH%" -NoLogo -NoProfile -STA -File "%~dp0release-ui.ps1" %*
set "VISIONF_EXIT=%ERRORLEVEL%"
if not "%VISIONF_EXIT%"=="0" pause
exit /b %VISIONF_EXIT%
