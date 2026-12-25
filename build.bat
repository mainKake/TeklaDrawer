@echo off
if not exist bin mkdir bin
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
"%CSC%" /nologo /target:winexe /out:bin\TeklaDrawer.exe /langversion:5 ^
  /reference:System.Windows.Forms.dll ^
  /reference:System.Drawing.dll ^
  /reference:lib\Tekla.Structures.dll ^
  /reference:lib\Tekla.Structures.Model.dll ^
  /reference:lib\Tekla.Structures.Drawing.dll ^
  /reference:lib\Tekla.Structures.Geometry3d.Compatibility.dll ^
  src\*.cs
if errorlevel 1 goto :fail
echo.
echo OK: bin\TeklaDrawer.exe
goto :end
:fail
echo.
echo Build failed
:end
pause
