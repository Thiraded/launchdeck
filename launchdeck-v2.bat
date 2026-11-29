@echo off
cd /d "%~dp0"
set "EXE=%~dp0src\LaunchDeck.UI\bin\Release\net11.0-windows\LaunchDeck.UI.exe"
if not exist "%EXE%" (
    dotnet build "%~dp0src\LaunchDeck.UI\LaunchDeck.UI.csproj" -c Release
)
start "" "%EXE%" %*
