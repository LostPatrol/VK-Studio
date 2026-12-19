param([ValidateSet('all','cpu','lcd','studio','startup')]$Target='all')
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
New-Item -ItemType Directory -Path build -Force | Out-Null
function Get-VerifiedDependency($name,$digest,$url) {
    if (!(Test-Path "build\$name")) {
        curl.exe --retry 3 -fsSL $url -o "build\$name"
        if ($LASTEXITCODE) { throw "Download failed: $name" }
    }
    if ((Get-FileHash "build\$name").Hash -ne $digest) { throw "Checksum failed: $name" }
}
if ($Target -in 'all','cpu','startup') {
    if (!(Test-Path build\AMDFamily17.bin) -or !(Test-Path build\IntelMSR.bin)) {
        Get-VerifiedDependency pawn.zip '09698897ce19b92f1043a2e322cfcf0b1fe823e0b576971b178a65244fb0af9d' 'https://github.com/namazso/PawnIO.Modules/releases/download/0.2.12/release_0_2_12.zip'
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $zip=[IO.Compression.ZipFile]::OpenRead("$PWD\build\pawn.zip")
        try {
            foreach($module in 'AMDFamily17.bin','IntelMSR.bin'){
                if (!(Test-Path "build\$module")){
                    [IO.Compression.ZipFileExtensions]::ExtractToFile($zip.GetEntry($module),"$PWD\build\$module")
                }
            }
        } finally {$zip.Dispose()}
    }
    if ((Get-FileHash build\IntelMSR.bin).Hash -ne '30A5A302283DE1E080DFEE99E686ECA91D7E53E911095CB91A320FB961F1CE12') {throw 'IntelMSR.bin checksum failed'}
    if ((Get-FileHash build\AMDFamily17.bin).Hash -ne 'DAE74615761B78BDF064DFB3E136252DDCC6FC727D88F14738D0E5800D427A91') {throw 'AMDFamily17.bin checksum failed'}
}
if ($Target -in 'all','lcd') {
    Get-VerifiedDependency yyjson.h '175867c5493a5df648cec566717fa1c29aa2f6096f5f0cf1efad0b65e1f6d7b3' 'https://raw.githubusercontent.com/ibireme/yyjson/0.12.0/src/yyjson.h'
    Get-VerifiedDependency yyjson.c 'ac2e9bbb2e2d9149d90878d40506a1d624fa0b33c979a11b61075c54782c6d6a' 'https://raw.githubusercontent.com/ibireme/yyjson/0.12.0/src/yyjson.c'
    Get-VerifiedDependency lusb0_usb.h 'e76f3ee6f230f7e4d28baaf989bb44eda17d93877a30147ca508651201f89c6c' 'https://raw.githubusercontent.com/mcuee/libusb-win32/2e8aaf2f1fa0b98a115015419c0689c16be3ec55/libusb/src/lusb0_usb.h'
}
$vs = & "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (!$vs) { throw 'Install MSVC x64 and Windows SDK' }
$setup = 'call "' + $vs + '\VC\Auxiliary\Build\vcvars64.bat" >nul && cd build'
$cc = 'cl /nologo /utf-8 /W4 /O2 /MD /std:c++20 /EHsc /DNOMINMAX /DWIN32_LEAN_AND_MEAN /I. '
if ($Target -in 'all','cpu','startup') {
    New-Item -ItemType Directory -Force build\startup | Out-Null
    $setup += ' && rc /nologo /fo cpu.res ..\src\cpu.rc && ' + $cc + '/c ..\src\cpu.cpp'
    if ($Target -ne 'startup') { $setup += ' && link /nologo cpu.obj cpu.res onecore.lib /out:vk-cpu.exe' }
    $setup += ' && link /nologo cpu.obj cpu.res onecore.lib /subsystem:windows /entry:mainCRTStartup /out:startup\vk-cpu.exe'
}
if ($Target -in 'all','lcd') {
    $setup += ' && ' + $cc + '/LD ..\src\render.cpp yyjson.c gdi32.lib user32.lib onecore.lib gdiplus.lib delayimp.lib /Fe:vk-render.dll /link /DELAYLOAD:gdiplus.dll'
    $setup += ' && ' + $cc + '..\src\lcd.cpp vk-render.lib hid.lib setupapi.lib gdi32.lib user32.lib /Fe:vk-lcd.exe'
}
if ($Target -ne 'studio') {
    & cmd.exe /d /c $setup
    if ($LASTEXITCODE) {throw 'MSVC build failed'}
}
if ($Target -in 'all','studio') {
    & "$PSScriptRoot\editor\build.ps1"
}



