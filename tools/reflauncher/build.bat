@echo off
rem Build reflauncher.exe (LOCAL RESEARCH TOOL ONLY - see README.md).
rem  1. generate .def files from the installed HP1 DLLs' export tables and import libraries from them (lib /def)
rem  2. compile + link x86 with MSVC (v143), delay-loading the engine DLLs so the exe can set the DLL directory
rem     to HP1\System at run time.
rem Usage: tools\reflauncher\build.bat   (from anywhere)
setlocal
set ROOT=%~dp0..\..
set SRC=%~dp0src
set HP1SYS=%ROOT%\HP1\System
set OUT=%ROOT%\build\reflauncher
set OBJ=%OUT%\obj
if not exist "%OBJ%" mkdir "%OBJ%"
if "%VSVARS%"=="" set VSVARS=D:\VS2022\VC\Auxiliary\Build\vcvarsall.bat
call "%VSVARS%" x86 >nul || goto :fail

for %%M in (Core Engine Window) do (
  python -I "%~dp0gen_def.py" "%HP1SYS%\%%M.dll" "%OBJ%\%%M.def" || goto :fail
  lib /nologo /def:"%OBJ%\%%M.def" /machine:x86 /out:"%OBJ%\%%M.lib" >nul || goto :fail
)

cl /nologo /c /O2 /MT /EHa /W3 /Zc:wchar_t- /std:c++17 /DUNICODE /D_UNICODE /D_CRT_SECURE_NO_WARNINGS /D_CRT_NON_CONFORMING_WCSTOK ^
   /Fo"%OBJ%\\" "%SRC%\main.cpp" "%SRC%\platform.cpp" || goto :fail
link /nologo /SUBSYSTEM:WINDOWS /MACHINE:X86 /OUT:"%OUT%\reflauncher.exe" /MAP:"%OUT%\reflauncher.map" "%OBJ%\main.obj" "%OBJ%\platform.obj" ^
   "%OBJ%\Core.lib" "%OBJ%\Engine.lib" "%OBJ%\Window.lib" delayimp.lib ^
   /DELAYLOAD:Core.dll /DELAYLOAD:Engine.dll /DELAYLOAD:Window.dll ^
   user32.lib kernel32.lib shell32.lib ole32.lib windowscodecs.lib gdi32.lib winmm.lib || goto :fail
echo Built %OUT%\reflauncher.exe
exit /b 0
:fail
echo BUILD FAILED
exit /b 1
