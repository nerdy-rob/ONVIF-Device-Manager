@echo off
rem Builds OnvifLens into build\, complete with .NET, so that it runs from that folder.
rem
rem Needs the .NET 10 SDK, and MSBuild with the C++ tools (toolset v142) for the player, so run it
rem from a Visual Studio developer prompt. What is in build\ is also what the installer installs.

setlocal
cd /d "%~dp0"
set OUT=%~dp0build
if exist "%OUT%" rmdir /s /q "%OUT%"

rem --- the C++ player: live555, odm.player.lib and odm.player.native.dll ---
msbuild odm\odm.player\odm.player.native\odm.player.native.vcxproj /p:Configuration=Release /p:Platform=x64 "/p:SolutionDir=%~dp0\" /m /nologo /v:minimal || exit /b 1

rem --- the player's process and the app, into the same folder ---
dotnet publish odm\odm.player\odm.player.host\odm.player.host.csproj -c Release -o "%OUT%" -v minimal || exit /b 1
dotnet publish odm\odm.ui.app\odm.ui.app.csproj -c Release -o "%OUT%" -v minimal || exit /b 1

copy /Y odm\odm.player\odm.player.native\bin\x64\Release\odm.player.native.dll "%OUT%" || exit /b 1
copy /Y libs\ffmpeg-n7.1-lgpl-shared\x64\bin\*.dll "%OUT%" || exit /b 1
xcopy /Y /I odm\odm.ui.views\images\wheel_zoom.cur "%OUT%\images\" || exit /b 1
xcopy /Y /I odm\odm.localization\locales\*.* "%OUT%\locales\" || exit /b 1
xcopy /Y /I odm\odm.ui.app\meta\*.* "%OUT%\meta\" || exit /b 1

echo Package complete.
