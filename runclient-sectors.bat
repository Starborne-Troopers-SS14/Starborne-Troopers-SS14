@echo off
rem ST14: the Release client, straight into the local server started by runserver-sectors.bat
rem the project below is taken from the current folder: go to the one of this file, or another copy of the game starts
cd /d "%~dp0"
dotnet run --project Content.Client -c Release --no-build -- --connect --connect-address localhost:1212
pause
