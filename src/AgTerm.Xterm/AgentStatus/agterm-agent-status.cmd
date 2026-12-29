@echo off
rem agterm-win-status-hook
if not defined AGTERM_SESSION_ID exit /b 0
setlocal EnableExtensions EnableDelayedExpansion
if defined AGTERMCTL (set "tool=!AGTERMCTL!") else set "tool=__AGTERMCTL_PATH__"
set "socketArgs="
set "paneArgs="
set "paneIdArgs="
if defined AGTERM_SOCKET set "socketArgs=--socket "!AGTERM_SOCKET!""
if defined AGTERM_PANE set "paneArgs=--pane "!AGTERM_PANE!""
if defined AGTERM_PANE_ID set "paneIdArgs=--pane-id "!AGTERM_PANE_ID!""
set "statusFlag="
if "%~2"=="--blink" set "statusFlag=--blink"
if "%~2"=="--auto-reset" set "statusFlag=--auto-reset"
rem cmd seeds RANDOM once a second, so hooks started together draw the same names; mkdir is atomic,
rem and a hook that loses the race draws again, and the attempt number keeps the next name apart from the
rem one it lost. No mkdir without TEMP: it would create the missing path,
rem or a folder at the drive root when TEMP is not set.
set "errorDir="
if defined TEMP if exist "!TEMP!\" for /l %%N in (1,1,20) do if not defined errorDir (
    set "candidate=!TEMP!\agterm-status-!RANDOM!-!RANDOM!-%%N"
    mkdir "!candidate!" 2>nul && set "errorDir=!candidate!"
)
rem a folder that takes no files would make cmd skip the call along with its redirect
if defined errorDir (
    set "errorFile=!errorDir!\stderr.txt"
    (type nul >"!errorFile!") 2>nul
    if not exist "!errorFile!" (
        rd /s /q "!errorDir!" >nul 2>&1
        set "errorDir="
    )
)
if not defined errorDir (
    call "!tool!" session status "%~1" --target "!AGTERM_SESSION_ID!" !socketArgs! !paneArgs! !paneIdArgs! !statusFlag! >nul
    echo Could not capture agent-status stderr in a temporary file. 1>&2
    exit /b 0
)
call "!tool!" session status "%~1" --target "!AGTERM_SESSION_ID!" !socketArgs! !paneArgs! !paneIdArgs! !statusFlag! >nul 2>"!errorFile!"
set "statusExit=!errorlevel!"
if not "!statusExit!"=="0" (
    set "statusLog=%~dp0agent-status.log"
    "!SystemRoot!\System32\WindowsPowerShell\v1.0\powershell.exe" -NoLogo -NoProfile -NonInteractive -Command "try { [IO.File]::AppendAllText($env:statusLog, ('[{0:o}] Status delivery failed: exit code {1}' -f [DateTime]::UtcNow, $env:statusExit) + [Environment]::NewLine + [IO.File]::ReadAllText($env:errorFile)) } catch { [Console]::Error.WriteLine('Could not write agent-status.log; status delivery exit code ' + $env:statusExit + '.'); [Console]::Error.Write([IO.File]::ReadAllText($env:errorFile)) }"
)
rd /s /q "!errorDir!" >nul 2>&1
exit /b 0
