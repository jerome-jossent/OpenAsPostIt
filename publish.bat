@echo off
rem Produit les 3 executables dans le dossier "OpenAsPostIt_JJ" :
rem   OpenAsPostIt.exe, InstallOpenAsPostIt.exe, UninstallOpenAsPostIt.exe
cd /d "%~dp0"

dotnet publish OpenAsPostIt\OpenAsPostIt.csproj -c Release -o OpenAsPostIt_JJ || goto :error
dotnet publish Install\InstallOpenAsPostIt.csproj -c Release -o OpenAsPostIt_JJ || goto :error
dotnet publish Uninstall\UninstallOpenAsPostIt.csproj -c Release -o OpenAsPostIt_JJ || goto :error

echo.
echo OK : les 3 exe sont dans "%~dp0OpenAsPostIt_JJ"
exit /b 0

:error
echo.
echo Echec de la publication.
exit /b 1
