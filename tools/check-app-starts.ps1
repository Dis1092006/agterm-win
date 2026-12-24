<#
Starts the published app on its own state directory, waits until it answers `agtermctl tree`, then stops
it. The release build runs it on x64 and on ARM64, where nobody starts the app otherwise.

The pipe name and the single-instance key derive from AGTERM_STATE_DIR, so the instance runs beside any
other agterm-win. WEBVIEW2_USER_DATA_FOLDER keeps it off the user's WebView2 profile. It is stopped by
its pid: `quit` is a keymap action with no wire command, and a clean exit is not what this proves.
#>
param(
    [Parameter(Mandatory)] [string] $AppDir,
    [int] $TimeoutSeconds = 90
)

$ErrorActionPreference = 'Stop'

$app = Join-Path $AppDir 'agterm-win.exe'
$cli = Join-Path $AppDir 'agtermctl.exe'
foreach ($file in $app, $cli) { if (-not (Test-Path $file)) { throw "not found: $file" } }

$temp = if ($env:RUNNER_TEMP) { $env:RUNNER_TEMP } else { $env:TEMP }
$stateDir = Join-Path $temp ('agterm-start-check-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Force $stateDir | Out-Null
$socket = Join-Path $stateDir 'agterm.sock'

# the app takes this script's environment; the script runs in its own pwsh, so the caller's is unchanged
Get-ChildItem Env: | Where-Object Name -like 'AGTERM_*' | ForEach-Object { Remove-Item "Env:$($_.Name)" }
$env:AGTERM_STATE_DIR = $stateDir
$env:WEBVIEW2_USER_DATA_FOLDER = Join-Path $stateDir 'webview2'

# shell execute: CreateProcess would hand the app this pwsh's inheritable handles, the runner's output
# pipe among them, and the step would then wait until the app exits
$start = [System.Diagnostics.ProcessStartInfo]::new($app)
$start.UseShellExecute = $true
$start.WorkingDirectory = $AppDir
$process = [System.Diagnostics.Process]::Start($start)

$deadline = (Get-Date).AddSeconds($TimeoutSeconds)
$answered = $false
while ((Get-Date) -lt $deadline -and -not $process.HasExited) {
    & $cli tree --socket $socket *> $null
    if ($LASTEXITCODE -eq 0) { $answered = $true; break }
    Start-Sleep -Seconds 2
}

$exited = $process.HasExited
if (-not $exited) { $process.Kill($true); $process.WaitForExit(30000) | Out-Null }
# WebView2 can hold its profile files a moment after the kill; a folder left in the temp directory is harmless
Remove-Item -Recurse -Force $stateDir -ErrorAction SilentlyContinue

if (-not $answered) {
    $reason = if ($exited) { "the app exited with code $($process.ExitCode) before it answered" } else { "the app did not answer within $TimeoutSeconds s" }
    Write-Error $reason -ErrorAction Continue
    exit 1
}
"the app answered on $socket"
