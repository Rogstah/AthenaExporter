@echo off
cd /d "%~dp0"
dotnet build AthenaExporter.sln -c Release -p:Platform=x64
if errorlevel 1 (pause & exit /b 1)
if not exist "AthenaExporter\bin\Release\net10.0\CUE4Parse-Natives.dll" echo WARNING: CUE4Parse-Natives.dll is missing from the output.
echo Output: AthenaExporter\bin\Release\net10.0\AthenaExporter.exe
pause
