@echo off
rem agterm-win-resume-hook
if not defined AGTERM_SESSION_ID exit /b 0
setlocal EnableExtensions EnableDelayedExpansion
if defined AGTERMCTL (set "tool=!AGTERMCTL!") else set "tool=__AGTERMCTL_PATH__"
rem agent-hook always exits 0, so a problem shows only on stderr.
rem cmd seeds !RANDOM! once a second, so hooks started together draw the same names; mkdir is atomic,
rem and a hook that loses the race draws again. No mkdir without TEMP: it would create the missing path.
set "errorDir="
if exist "!TEMP!\" for /l %%N in (1,1,20) do if not defined errorDir (
    set "candidate=!TEMP!\agterm-resume-!RANDOM!-!RANDOM!-!RANDOM!"
    mkdir "!candidate!" 2>nul && set "errorDir=!candidate!"
)
if not defined errorDir (
    call "!tool!" agent-hook resume "%~1" "%~2" >nul 2>nul
    exit /b 0
)
set "errorFile=!errorDir!\stderr.txt"
call "!tool!" agent-hook resume "%~1" "%~2" >nul 2>"!errorFile!"
for %%F in ("!errorFile!") do set "errorSize=%%~zF"
if not "!errorSize!"=="0" (
    >>"%~dp0agent-resume.log" (
        echo [%date% %time%] agent-hook resume %~1 %~2
        type "!errorFile!"
    ) 2>nul
)
rd /s /q "!errorDir!" >nul 2>&1
exit /b 0
