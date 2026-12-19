$ErrorActionPreference='Stop'
Set-Location (Split-Path $PSScriptRoot -Parent)
$vs = & "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
New-Item -ItemType Directory -Force build/tests/monitor-test | Out-Null
$setup = 'call "' + $vs + '\VC\Auxiliary\Build\vcvars64.bat" >nul && cd build\tests\monitor-test'
& cmd.exe /d /c ($setup+' && cl /nologo /utf-8 /O2 /MD /std:c++20 /EHsc /DNOMINMAX /DWIN32_LEAN_AND_MEAN ..\..\..\tests\monitor.cpp gdi32.lib onecore.lib && monitor.exe')
if($LASTEXITCODE){throw "Monitor test failed or GPU counters unavailable ($LASTEXITCODE)"}
