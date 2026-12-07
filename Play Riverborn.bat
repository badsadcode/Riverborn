@echo off
rem Double-click to play Riverborn: builds the C#, then starts the game. Extra arguments pass through (e.g. -- --low).
set GODOT=D:\GODOT472\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64.exe
cd /d "%~dp0"
dotnet build Riverborn.csproj -v q -nologo || (pause & exit /b 1)
"%GODOT%" --path "%~dp0" %*
