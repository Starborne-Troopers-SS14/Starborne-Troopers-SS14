@echo off
rem ST14: the Release client, straight into the local server started by runserver-sectors.bat
dotnet run --project Content.Client -c Release --no-build -- --connect --connect-address localhost:1212
pause
