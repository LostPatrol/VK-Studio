# Isolated WPF and existing vk-lcd bench tests only. Never stop or start the physical display.
$ErrorActionPreference='Stop'
Set-Location (Split-Path $PSScriptRoot -Parent)
$base=Join-Path $PWD ('build\tests\studio-'+(Get-Date -Format 'yyyyMMdd-HHmmss-fff'))
New-Item -ItemType Directory $base | Out-Null
$editor="$PWD\build\VK-Studio.exe"
$lcd="$PWD\build\vk-lcd.exe"
$files=@('build\vk-cpu.exe','build\vk-lcd.exe','build\vk-render.dll')+(Get-ChildItem src,themes -File).FullName
$before=Get-FileHash $files
$before|Export-Csv "$base\before.csv"
function Assert-StudioResult($pass,$description){ if(!$pass){throw "$description ($base)"} }
function Start-StudioTest($mode,$d){
    New-Item -ItemType File "$d\test-only.marker" | Out-Null
    $argsList=if($mode -eq 'test'){"--test ""$d"""}else{"--lifecycle ""$d"" $mode"}
    Start-Process -FilePath $editor -ArgumentList $argsList -WindowStyle Hidden -PassThru
}
function Wait-StudioTest($p,$d,$code){
    Assert-StudioResult ($p.WaitForExit(30000)) "Timeout for Studio test PID $($p.Id)"
    if(Test-Path "$d\editor-error.txt"){throw (Get-Content -Raw "$d\editor-error.txt")}
    Assert-StudioResult ($p.ExitCode -eq $code) "Studio exit $($p.ExitCode), expected $code"
}
function Get-PreviewChild($p){
    @(Get-CimInstance Win32_Process -Filter "ParentProcessId=$($p.Id) AND Name='ffmpeg.exe'")|Select-Object -ExpandProperty ProcessId
}
"Test output $base"
Wait-StudioTest (Start-StudioTest test $base) $base 0
'PASS editing, validation, library, archive'
$ui=New-Item -ItemType Directory "$base\ui"
Copy-Item themes\dashboard.json "$ui\input.json"
Wait-StudioTest (Start-StudioTest ui $ui) $ui 0
'PASS window, inspector, library, unchanged close'
foreach($case in @('close-png','discard-gif','interrupt-png','interrupt-mp4')){
    $mode,$ext=$case.Split('-')
    $d=(New-Item -ItemType Directory "$base\$case").FullName
    $media="测试 素材.$ext"
    $options=if($ext -eq 'png'){@('-frames:v','1')}else{@('-t','1')}
    & ffmpeg.exe -nostdin -hide_banner -loglevel error -f lavfi -i 'testsrc2=size=320x240:rate=8:duration=1' -threads 1 @options "$d\$media"
    Assert-StudioResult ($LASTEXITCODE -eq 0) 'Failed generating fixtures'
    $theme=@{external='数据.json';pages=@(@{background=$media;fit='contain';fps=8;items=@()})}
    $theme|ConvertTo-Json -Depth 8|Set-Content -LiteralPath "$d\input.json" -Encoding utf8
    $p=Start-StudioTest $mode $d
    $entry="$d\Display\current.json"
    for($i=0;$i -lt 120 -and !(Test-Path "$entry.info") -and !$p.HasExited;$i++){Start-Sleep -Milliseconds 100}
    if($p.HasExited){Wait-StudioTest $p $d 0}
    Assert-StudioResult (Test-Path $entry) 'Isolated publish failed'
    $published=Get-Content $entry -Raw | ConvertFrom-Json
    Assert-StudioResult ($published.external -eq "$d\数据.json") 'Live data path changed'
    Assert-StudioResult ($published.pages[0].background -match '^assets/') 'Volatile media path'
    $hash=(Get-FileHash $entry).Hash
    $b=Start-Process -FilePath $lcd -ArgumentList "bench ""$entry"" 6 ""$d\last.bmp""" -WindowStyle Hidden -PassThru -RedirectStandardOutput "$d\frames.log" -RedirectStandardError "$d\err.log"
    Start-Sleep -Milliseconds 850
    $pidStart=Get-PreviewChild $b
    $preview=Get-PreviewChild $p
    New-Item -ItemType File "$d\bench.ready" | Out-Null
    Wait-StudioTest $p $d $(if($mode -eq 'interrupt'){17}else{0})
    Start-Sleep -Milliseconds 300
    Assert-StudioResult (!$b.HasExited) 'Playback did not outlive editor'
    Assert-StudioResult (!(Get-PreviewChild $p)) 'Studio decoder left over'
    if($ext -ne 'png'){
        Assert-StudioResult ($pidStart -and $preview -and ($pidStart -eq (Get-PreviewChild $b))) 'Playback decoder changed'
    }
    Assert-StudioResult ($hash -eq (Get-FileHash $entry).Hash) 'Close changed the published file'
    Assert-StudioResult ($b.WaitForExit(10000) -and $b.ExitCode -eq 0) 'Playback failed'
    $log=Get-Content "$d\frames.log" -Raw
    Assert-StudioResult ($log -match 'dashboard frames=(\d+)' -and [int]$Matches[1] -ge $(if($ext -eq 'png'){3}else{40})) 'Not enough frames'
    "PASS $case   Studio PID $($p.Id)   bench PID $($b.Id)   preview $preview   playback $pidStart   $(Get-Content "$d\frames.log" -Tail 1)"
}
$after=Get-FileHash $files
$after|Export-Csv "$base\after.csv"
Assert-StudioResult (!(Compare-Object $before $after -Property Path,Hash)) 'Protected files changed'
"PASS $base"
