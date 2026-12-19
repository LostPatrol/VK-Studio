param([ValidateRange(5,7200)][int]$Seconds=60,[string]$Csv)
$ErrorActionPreference='Stop'
function Read-Snapshot {
    Get-CimInstance Win32_PerfRawData_PerfProc_Process -Filter "Name='vk-cpu' OR Name='vk-lcd'" | Select-Object Name,IDProcess,WorkingSetPrivate,PrivateBytes,PercentProcessorTime,Timestamp_Sys100NS,ThreadCount,HandleCount
}
$start=Read-Snapshot
if(!$start){throw 'No probes running'}
$rows=foreach($i in 0..[math]::Floor($Seconds/5)){
    $now=if($i){Start-Sleep -Seconds 5;Read-Snapshot}else{$start}
    foreach($p in $now){
        $q=$start|Where-Object IDProcess -eq $p.IDProcess
        if(!$q){continue}
        $s=($p.Timestamp_Sys100NS-$q.Timestamp_Sys100NS)/1e7
        [pscustomobject]@{Name=$p.Name;PID=$p.IDProcess;Seconds=$s;PrivateWSKiB=$p.WorkingSetPrivate/1024;CommitKiB=$p.PrivateBytes/1024;CpuMs=($p.PercentProcessorTime-$q.PercentProcessorTime)/10000;Handles=$p.HandleCount;Threads=$p.ThreadCount}
    }
}
if($Csv){$rows|Export-Csv -LiteralPath $Csv}
$rows|Group-Object Name |ForEach-Object {
    $r=$_.Group
    $end=$r[-1]
    if(!$end.Seconds){throw "Probe stopped: $($end.Name)"}
    [pscustomobject]@{Name=$_.Name;Seconds=$end.Seconds;MeanPrivateWSKiB=($r|Measure-Object PrivateWSKiB -Average).Average;MaxPrivateWSKiB=($r|Measure-Object PrivateWSKiB -Maximum).Maximum;MeanCommitKiB=($r|Measure-Object CommitKiB -Average).Average;CpuMsPerSecond=$end.CpuMs/$end.Seconds;Handles=$end.Handles;Threads=$end.Threads}
} |Format-List
