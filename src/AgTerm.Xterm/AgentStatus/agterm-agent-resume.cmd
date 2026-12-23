@echo off
rem agterm-win-resume-hook
if not defined AGTERM_SESSION_ID exit /b 0
setlocal EnableExtensions EnableDelayedExpansion
if defined AGTERMCTL (set "tool=!AGTERMCTL!") else set "tool=__AGTERMCTL_PATH__"
rem agent-hook always exits 0, so a problem shows only on stderr.
rem cmd seeds RANDOM once a second, so hooks started together draw the same names; mkdir is atomic,
rem and a hook that loses the race draws again, and the attempt number keeps the next name apart from the
rem one it lost. No mkdir without TEMP: it would create the missing path,
rem or a folder at the drive root when TEMP is not set.
set "errorDir="
if defined TEMP if exist "!TEMP!\" for /l %%N in (1,1,20) do if not defined errorDir (
    set "candidate=!TEMP!\agterm-resume-!RANDOM!-!RANDOM!-%%N"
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
    call "!tool!" agent-hook resume "%~1" "%~2" >nul 2>nul
    exit /b 0
)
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
