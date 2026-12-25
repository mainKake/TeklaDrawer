@echo off
setlocal
dotnet build TeklaDrawer.sln -c Release
if errorlevel 1 goto :fail
echo.
echo OK: TeklaDrawer.sln
goto :end
:fail
echo.
echo Build failed
:end
endlocal
