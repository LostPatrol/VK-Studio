$ErrorActionPreference='Stop'
Push-Location (Split-Path $PSScriptRoot -Parent)
try {
    if (!(Test-Path build\startup\vk-cpu.exe)) { & ./build.ps1 startup }
    $vs = & "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -requires Microsoft.Component.MSBuild -property installationPath
    $wpf="$env:windir\Microsoft.NET\Framework64\v4.0.30319\WPF"
    $sources=(Get-ChildItem -LiteralPath $PSScriptRoot -Filter *.cs).FullName
    New-Item -ItemType Directory build -Force | Out-Null
    & "$vs\MSBuild\Current\Bin\Roslyn\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 /out:build\VK-Studio.exe /resource:editor\Studio.xaml,Studio.xaml /resource:build\startup\vk-cpu.exe,vk-cpu.exe /r:Microsoft.CSharp.dll "/r:$wpf\WindowsBase.dll" "/r:$wpf\PresentationCore.dll" "/r:$wpf\PresentationFramework.dll" /r:System.Xaml.dll /r:System.Web.Extensions.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Management.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll $sources
    if ($LASTEXITCODE) {throw 'Studio build failed'}
} finally { Pop-Location }

