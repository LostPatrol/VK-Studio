$ErrorActionPreference="Stop"
Set-Location (Split-Path $PSScriptRoot -Parent)
$type=[Reflection.Assembly]::LoadFile("$PWD\build\VK-Studio.exe").GetType('Studio')
function Invoke-StudioStatic([string]$method,[object[]]$paramsList){
    $type.GetMethod($method,[Reflection.BindingFlags]'NonPublic,Static').Invoke($null,$paramsList)
}
$s=Invoke-StudioStatic Scheduler @()
$protected=Invoke-StudioStatic ProtectedSampler @($false)
foreach($cpu in $true,$false){
    $path=if($cpu){$protected}else{"$PWD\build\VK-Studio.exe"}
    $t=Invoke-StudioStatic LogonTask @($s,$cpu,$path)
    $xml=([xml]$t.XmlText).Task
    $sid=[Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    $level=if($cpu){1}else{0}
    $arg=if($cpu){'startup'}else{'--startup-display'}
    if($xml.Triggers.LogonTrigger.Delay){throw "Unexpected logon delay"}
    if($t.Triggers.Count -ne 1 -or $t.Triggers.Item(1).Type -ne 9 -or $xml.Triggers.LogonTrigger.UserId -ne $sid -or !$t.Triggers.Item(1).Enabled){throw 'Bad trigger'}
    if($xml.Principals.Principal.UserId -ne $sid -or $t.Principal.LogonType -ne 3 -or $t.Principal.RunLevel -ne $level){throw 'Bad principal'}
    if($t.Actions.Count -ne 1 -or $t.Actions.Item(1).Path -ne $path -or $t.Actions.Item(1).Arguments -ne $arg){throw 'Bad action'}
    if($t.Settings.ExecutionTimeLimit -ne 'PT0S' -or $t.Settings.DisallowStartIfOnBatteries -or $t.Settings.StopIfGoingOnBatteries -or $t.Settings.MultipleInstances -ne 2){throw 'Bad settings'}
    if($cpu -and !$path.StartsWith("$env:ProgramFiles\VK Studio\")){throw 'Unprotected CPU path'}
    $fake=[System.Dynamic.ExpandoObject]::new()
    $fake.Enabled=$true
    $fake.Definition=$t
    $t.Actions.Item(1).Path="$PWD\build\VK-Studio.exe"
    if(!(Invoke-StudioStatic MatchesTask @($fake,$cpu,"$PWD\build\VK-Studio.exe"))){throw 'Status mismatch'}
    $fake.Enabled=$false
    if(Invoke-StudioStatic MatchesTask @($fake,$cpu,"$PWD\build\VK-Studio.exe")){throw 'Disabled task treated as enabled'}
    "PASS $arg"
}



$vs = & "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
New-Item -ItemType Directory -Force build/tests/startup-test | Out-Null
$setup = 'call "' + $vs + '\VC\Auxiliary\Build\vcvars64.bat" >nul && cd build\tests\startup-test'
& cmd.exe /d /c ($setup+' && cl /nologo /utf-8 /O2 /MD /std:c++20 /EHsc ..\..\..\tests\startup_retry.cpp && startup_retry.exe')
if($LASTEXITCODE){throw "Startup retry test failed ($LASTEXITCODE)"}
& cmd.exe /d /c ($setup+' && cl /nologo /utf-8 /O2 /MD /std:c++20 /EHsc /DNOMINMAX ..\..\..\tests\connection.cpp && connection.exe')
if($LASTEXITCODE){throw "Display recovery test failed ($LASTEXITCODE)"}
