@echo off
chcp 65001 >nul
setlocal

set "ROOT=%~dp0"
set "PUBLISH=%ROOT%publish"
set "TEMP_HOST=%PUBLISH%\host_temp"

@rem Shutting down background build servers to avoid file locks
dotnet build-server shutdown >nul 2>&1

if exist "%PUBLISH%" rd /s /q "%PUBLISH%"
mkdir "%PUBLISH%"

dotnet build "%ROOT%src\osu.Game.Rulesets.Minecraft\osu.Game.Rulesets.Minecraft.csproj" -c Release
if errorlevel 1 (
    echo [ERROR] Ruleset build failed!
    if /i "%~1"=="/nopause" exit /b 1
    pause
    exit /b 1
)

dotnet publish "%ROOT%src\Minecraft4OSU.Host\Minecraft4OSU.Host.csproj" -c Release -r win-x64 --no-self-contained /p:PublishSingleFile=true /p:IncludeNativeLibrariesForSelfExtract=true /p:DebugType=None /p:DebugSymbols=false -o "%TEMP_HOST%"
if errorlevel 1 (
    echo [ERROR] Host publish failed!
    if /i "%~1"=="/nopause" exit /b 1
    pause
    exit /b 1
)

copy /y "%TEMP_HOST%\Minecraft4OSU.Host.exe" "%PUBLISH%\Minecraft4OSU.Host.exe" >nul
copy /y "%ROOT%src\osu.Game.Rulesets.Minecraft\bin\Release\net10.0\osu.Game.Rulesets.Minecraft.dll" "%PUBLISH%\osu.Game.Rulesets.Minecraft.dll" >nul
if exist "%TEMP_HOST%" rd /s /q "%TEMP_HOST%"

echo Published to: %PUBLISH%

if /i "%~1"=="/nopause" exit /b 0
pause
