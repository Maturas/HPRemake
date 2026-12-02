@echo off
rem Build reflauncher2.exe - HP2 reference launcher (LOCAL RESEARCH TOOL ONLY - see README.md).
rem  1. generate .def files from the export tables of the extracted HP2 DLLs (work\hp2\install\system) and import
rem     libraries from them (lib /def), with the HP1 tool's gen_def.py
rem  2. compile + link x86 with MSVC (v143): our main.cpp + the HP1 tool's shared platform.cpp/ue1.h (unchanged),
rem     delay-loading the engine DLLs so the exe can set the DLL directory at run time.
rem Usage: tools\reflauncher2\build.bat   (from anywhere)
rem   set ROOT=... to override the folder that holds work\ and build\ (default: the repository root; from an agent
rem   worktree under .claude\worktrees\ the main checkout, so it builds against the shared data and build\reflauncher2\).
setlocal
if "%ROOT%"=="" for %%I in ("%~dp0..\..") do set "ROOT=%%~fI"
set "_WT=%ROOT:\.claude\worktrees\=|%"
for /f "delims=|" %%A in ("%_WT%") do set "ROOT=%%A"
set SRC=%~dp0src
set SHARED=%~dp0..\reflauncher
set HP2SYS=%ROOT%\work\hp2\install\system
set OUT=%ROOT%\build\reflauncher2
set OBJ=%OUT%\obj
if not exist "%OBJ%" mkdir "%OBJ%"
if "%VSVARS%"=="" set VSVARS=D:\VS2022\VC\Auxiliary\Build\vcvarsall.bat
call "%VSVARS%" x86 >nul || goto :fail

for %%M in (Core Engine Window) do (
  python -I "%SHARED%\gen_def.py" "%HP2SYS%\%%M.dll" "%OBJ%\%%M.def" || goto :fail
  lib /nologo /def:"%OBJ%\%%M.def" /machine:x86 /out:"%OBJ%\%%M.lib" >nul || goto :fail
)

cl /nologo /c /O2 /MT /EHa /W3 /Zc:wchar_t- /std:c++17 /DUNICODE /D_UNICODE /D_CRT_SECURE_NO_WARNINGS /D_CRT_NON_CONFORMING_WCSTOK ^
   /I"%SHARED%\src" /Fo"%OBJ%\\" "%SRC%\main.cpp" "%SHARED%\src\platform.cpp" || goto :fail
link /nologo /SUBSYSTEM:WINDOWS /MACHINE:X86 /OUT:"%OUT%\reflauncher2.exe" /MAP:"%OUT%\reflauncher2.map" "%OBJ%\main.obj" "%OBJ%\platform.obj" ^
   "%OBJ%\Core.lib" "%OBJ%\Engine.lib" "%OBJ%\Window.lib" delayimp.lib ^
   /DELAYLOAD:Core.dll /DELAYLOAD:Engine.dll /DELAYLOAD:Window.dll ^
   user32.lib kernel32.lib shell32.lib ole32.lib windowscodecs.lib gdi32.lib winmm.lib || goto :fail
echo Built %OUT%\reflauncher2.exe
exit /b 0
:fail
echo BUILD FAILED
exit /b 1
