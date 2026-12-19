# Offline functional tests. No USB access, UAC or changes to installed software.
$ErrorActionPreference='Stop'
Set-Location (Split-Path $PSScriptRoot -Parent)
$root=$PWD.Path
$d=Join-Path $root ('build/tests/check-'+(Get-Date -Format 'yyyyMMdd-HHmmss-fff'))
New-Item -Type Directory -Path $d -Force | Out-Null
$exe="$root\build\vk-lcd.exe"
function Assert-VkCheck($ok,$reason){if(!$ok){throw $reason}}
function Write-VkJson($file,$obj){$obj | ConvertTo-Json -Depth 15 | Set-Content -LiteralPath $file -Encoding utf8}
function Invoke-VkBench($json,$seconds,$file){
    $log= & $exe bench $json $seconds $file
    Assert-VkCheck ($LASTEXITCODE -eq 0 -and (Get-Item $file).Length -eq 921654) "bench failed $file"
    $log
}
function Read-VkPixel($file,$x,$y){
    $raw=[IO.File]::ReadAllBytes($file)
    [BitConverter]::ToUInt32($raw,54+4*($y*480+$x)) -band 0xFFFFFF
}
$p=Start-Process "$root\build\VK-Studio.exe" -ArgumentList '--test',('"{0}"' -f $d) -PassThru -WindowStyle Hidden
Assert-VkCheck ($p.WaitForExit(18000) -and $p.ExitCode -eq 0) "Studio test failed in $d"
$base=@{type='bar';x=0;y=0;w=480;h=40;color='#00FF00';track='#000000';key='ext.value';warn=85;alert='#FF0000'}
$main=@{name='本地';items=@($base,@{type='text';text='{ext.status}';x=10;y=100;w=400;h=60})}
$data=@{external='data.json';ttl=30;pages=@($main)}
Write-VkJson "$d\外部.json" $data
Write-VkJson "$d\data.json" @{value=50;status='中文 / external'}
Invoke-VkBench "$d\外部.json" 1 "$d\value.bmp"
Assert-VkCheck ((Read-VkPixel "$d\value.bmp" 239 10) -eq 0x00FF00 -and (Read-VkPixel "$d\value.bmp" 240 10) -eq 0) 'bar geometry'
Write-VkJson "$d\data.json" @{value=95}
Invoke-VkBench "$d\外部.json" 1 "$d\high.bmp"
Assert-VkCheck ((Read-VkPixel "$d\high.bmp" 200 10) -eq 0xFF0000) 'warn color'
$alert=@{items=@();when='ext.value';above=85;color='#112233'}
$data.pages=@($main,$alert)
Write-VkJson "$d\外部.json" $data
Invoke-VkBench "$d\外部.json" 1 "$d\alert.bmp"
Assert-VkCheck ((Read-VkPixel "$d\alert.bmp" 0 0) -eq 0x112233) 'condition'
(Get-Item "$d\data.json").LastWriteTimeUtc=[DateTime]::UtcNow.AddSeconds(-60)
Invoke-VkBench "$d\外部.json" 1 "$d\stale.bmp"
Assert-VkCheck ((Read-VkPixel "$d\stale.bmp" 100 10) -eq 0) 'data expiry'
$theme=@{pages=@(@{color='#102030';seconds=1;items=@()},@{color='#801122';seconds=1;items=@()})}
Write-VkJson "$d\cycle.json" $theme
$lines=Invoke-VkBench "$d\cycle.json" 3 "$d\cycle.bmp"
Assert-VkCheck (($lines -match 'page=2').Count -gt 0) 'page rotation'
$p=Start-Process $exe -ArgumentList 'bench',('"{0}\cycle.json"' -f $d),'7',('"{0}\reload.bmp"' -f $d) -PassThru -WindowStyle Hidden -RedirectStandardOutput "$d\log.txt" -RedirectStandardError "$d\err.txt"
Start-Sleep -Milliseconds 1300
'{'|Set-Content "$d\cycle.json"
Start-Sleep -Milliseconds 1600
Write-VkJson "$d\cycle.json" @{pages=@(@{color='#556677';items=@()})}
Assert-VkCheck ($p.WaitForExit(12000) -and $p.ExitCode -eq 0 -and (Read-VkPixel "$d\reload.bmp" 0 0) -eq 0x556677 -and (Select-String -Path "$d\err.txt" -Quiet -Pattern 'Theme rejected')) 'hot reload / rejection'
foreach($ext in 'png','jpg','gif','mp4'){
    $media="背景 文件.$ext"
    $opt=if($ext -in 'png','jpg'){@('-frames:v','1')}else{@('-t','1')}
    & ffmpeg.exe -nostdin -hide_banner -loglevel error -f lavfi -i 'testsrc2=size=512x288:rate=12:duration=1' -threads 1 @opt "$d\$media"
    Assert-VkCheck ($LASTEXITCODE -eq 0) "fixture $ext"
    Write-VkJson "$d\$ext.json" @{pages=@(@{background=$media;fps=10;items=@(@{type='image';file='背景 文件.png';x=15;y=15;w=32;h=32})})}
    $lines=Invoke-VkBench "$d\$ext.json" 3 "$d\$ext.bmp"
    $lines[-1]
    Assert-VkCheck ((Read-VkPixel "$d\$ext.bmp" 100 100) -ne (Read-VkPixel "$d\$ext.bmp" 380 100)) "pixel test $ext"
    if($ext -in 'mp4','gif'){Assert-VkCheck ($lines[-1] -match 'frames=(2\d|30) ') "loop $ext"}
}
$lines=Invoke-VkBench "$root\themes\orbit.json" 2 "$d\orbit.bmp"
Assert-VkCheck ($lines[-1] -match 'frames=(1\d|20) ') 'motion'
"PASS $d"
