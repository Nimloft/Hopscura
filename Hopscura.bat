@echo off
setlocal EnableExtensions EnableDelayedExpansion
title Hopscura

rem ===========================================================================
rem  Hopscura
rem  Entry point: menu loop + command dispatch.
rem  Structure: :MAIN draws the menu, each option calls a :Task* label,
rem             every task returns to :MAIN. :END is the only exit path.
rem ===========================================================================

set "APP_NAME=Hopscura"
set "APP_VERSION=1.6.0"
set "APP_DIR=%~dp0"
if "%APP_DIR:~-1%"=="\" set "APP_DIR=%APP_DIR:~0,-1%"
set /a EMPTY=0

:MAIN
cls
call :Banner
echo   [1] Session history and server changes
echo   [2] VPN controls, entry server firewall and profiles
echo   [3] Rank international exits without connecting
echo   [4] Privacy Mode - shortlist international exits without direct probes
echo   [5] Connect fastest outside my country - both hops, replaces the entry server rules
echo   [I] Info
echo   [Q] Quit
echo.
set "CHOICE="
set /p "CHOICE=  Select an option: "
call :Trim CHOICE

rem Guard against empty input / closed stdin so the loop cannot spin forever.
if not defined CHOICE (
    set /a EMPTY+=1
    if !EMPTY! GEQ 3 goto :END
    goto :MAIN
)
set /a EMPTY=0

if /i "!CHOICE!"=="1" (
    call :TaskOne
    goto :MAIN
)
if /i "!CHOICE!"=="2" (
    call :TaskTwo
    goto :MAIN
)
if /i "!CHOICE!"=="3" (
    call :TaskThree
    goto :MAIN
)
if /i "!CHOICE!"=="4" (
    call "%APP_DIR%\com.nimloft.obscura.sdPlugin\elevated\Hopscura.cmd" -RankOnly -PrivacyMode -Learned -Where International
    goto :MAIN
)
if /i "!CHOICE!"=="5" (
    call "%APP_DIR%\com.nimloft.obscura.sdPlugin\elevated\Hopscura.cmd" -BothHops Abroad -Learned
    goto :MAIN
)
if /i "!CHOICE!"=="I" (
    call :ShowInfo
    goto :MAIN
)
if /i "!CHOICE!"=="Q" goto :END

echo.
echo   Invalid option: "!CHOICE!"
call :Pause
goto :MAIN


rem ---------------------------------------------------------------------------
rem  Tasks
rem ---------------------------------------------------------------------------

:TaskOne
call "%APP_DIR%\com.nimloft.obscura.sdPlugin\elevated\Hopscura.cmd" -History
exit /b

:TaskTwo
call "%APP_DIR%\com.nimloft.obscura.sdPlugin\elevated\Hopscura.cmd" -Learned
exit /b

:TaskThree
call "%APP_DIR%\com.nimloft.obscura.sdPlugin\elevated\Hopscura.cmd" -RankOnly -Learned -Where International
exit /b
rem ---------------------------------------------------------------------------
rem  Helpers
rem ---------------------------------------------------------------------------

:Banner
echo.
echo   %APP_NAME% v%APP_VERSION%
echo   ===============================================================
exit /b 0

:ShowInfo
cls
call :Banner
echo   Version : %APP_VERSION%
echo   Folder  : %APP_DIR%
echo   Host    : %COMPUTERNAME%
echo   User    : %USERNAME%
echo.
call :Pause
exit /b 0

:Pause
echo.
echo   Press any key to continue . . .
pause >nul
exit /b 0

:Trim
rem Strips leading spaces from the variable named in %1.
for /f "tokens=* delims= " %%a in ("!%~1!") do set "%~1=%%a"
exit /b 0


:END
cls
echo.
echo   Goodbye.
echo.
endlocal
exit /b 0
