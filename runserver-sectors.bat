@echo off
rem ST14: a local server with the sector war on. Build Release first (dotnet build Content.Server -c Release).
rem The development preset sets game.map to Dev, which turns sector rounds off: it is cleared here, and the lobby
rem is on so a side can be picked. The war, its saves and the sector maps live in bin\Content.Server\data.
rem the project below is taken from the current folder: go to the one of this file, or another copy of the game starts
cd /d "%~dp0"
dotnet run --project Content.Server -c Release --no-build -- --cvar game.map= --cvar st14.sector_rounds=true --cvar game.lobbyenabled=true
pause
