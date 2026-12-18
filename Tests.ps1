param([switch]$ValidateWindowsXml,[switch]$IntegrationSettings,[switch]$LiveLocation,[switch]$AlgorithmOnly)
$ErrorActionPreference = 'Stop'
if ($AlgorithmOnly -and ($ValidateWindowsXml -or $IntegrationSettings -or $LiveLocation)) { throw 'AlgorithmOnly 不能与桌面、任务或定位实测选项一起使用。' }
. (Join-Path $PSScriptRoot 'Worker.ps1') -LibraryOnly
$script:checks = 0
function Assert($condition, [string]$label) { if (!$condition) { throw "测试失败：$label" }; $script:checks++ }
function Config([string]$mode = 'Solar', $lat = 39.9042, $lon = 116.4074) {
    [pscustomobject]@{Version=1;Mode=$mode;Latitude=$lat;Longitude=$lon;LightTime='07:00';DarkTime='19:00';Country='中国'}
}
function Utc([string]$value) { [datetime]::Parse($value, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::RoundtripKind).ToUniversalTime() }
function Plan($c,[string]$time,[string]$zone) { Get-Plan $c (Utc $time) ([TimeZoneInfo]::FindSystemTimeZoneById($zone)) }
function Near([string]$actual,[string]$expected,[string]$label) {
    Assert ($actual -ne '--') "$label 有事件"
    $a=[datetime]::ParseExact($actual,'HH:mm',[Globalization.CultureInfo]::InvariantCulture)
    $b=[datetime]::ParseExact($expected,'HH:mm',[Globalization.CultureInfo]::InvariantCulture)
    Assert ([math]::Abs(($a-$b).TotalMinutes)-le 12) "$label（$actual，参考 $expected，容差12分钟）"
}
$c=Config
foreach($sample in @(@('2026-03-20','06:16','18:26'),@('2026-06-21','04:46','19:46'),@('2026-09-23','06:02','18:10'),@('2026-12-21','07:32','16:52'))) {
    $p=Plan $c ($sample[0]+'T04:00:00Z') 'China Standard Time'
    Near $p.LightTime $sample[1] "北京$($sample[0])日出"
    Near $p.DarkTime $sample[2] "北京$($sample[0])日落"
    Assert $p.IsLight '北京当地中午浅色'
    Assert ((Utc $p.NextRiseUtc)-gt (Utc ($sample[0]+'T04:00:00Z'))) '下次日出在未来'
}
$london=Config 'Solar' 51.5074 -0.1278
$p=Plan $london '2026-06-21T12:00:00Z' 'GMT Standard Time'
Near $p.LightTime '04:43' '伦敦夏季日出'; Near $p.DarkTime '21:21' '伦敦夏季日落'
$before=Plan $london '2026-03-28T12:00:00Z' 'GMT Standard Time'
$after=Plan $london '2026-03-29T12:00:00Z' 'GMT Standard Time'
$delta=([datetime]::ParseExact($after.LightTime,'HH:mm',$inv)-[datetime]::ParseExact($before.LightTime,'HH:mm',$inv)).TotalMinutes
Assert ($delta -gt 50 -and $delta -lt 65) '伦敦夏令时转换'
$sydney=Config 'Solar' -33.8688 151.2093
$p=Plan $sydney '2026-12-21T01:00:00Z' 'AUS Eastern Standard Time'
Near $p.LightTime '05:41' '悉尼夏季日出'; Near $p.DarkTime '20:06' '悉尼夏季日落'
$la=Config 'Solar' 34.0522 -118.2437
$p=Plan $la '2026-06-21T19:00:00Z' 'Pacific Standard Time'
Near $p.LightTime '05:42' '洛杉矶夏季日出'; Near $p.DarkTime '20:07' '洛杉矶夏季日落'
Assert $p.IsLight '洛杉矶当地中午浅色'
$p=Plan $la '2026-06-22T04:00:00Z' 'Pacific Standard Time'
Assert (!$p.IsLight) 'UTC跨日后的洛杉矶晚间深色'
Assert ($p.LocalDate -eq '2026-06-21') '保留当地日期而非UTC日期'
$p=Plan (Config 'Solar' 69.6492 18.9553) '2026-06-21T12:00:00Z' 'W. Europe Standard Time'
Assert ($p.Polar -eq 'PolarDay' -and $p.IsLight) '北极圈极昼浅色'
$p=Plan (Config 'Solar' 69.6492 18.9553) '2026-12-21T12:00:00Z' 'W. Europe Standard Time'
Assert ($p.Polar -eq 'PolarNight' -and !$p.IsLight) '北极圈极夜深色'
$p=Plan (Config 'Solar' 90 0) '2026-06-21T12:00:00Z' 'UTC'
Assert ($p.Polar -eq 'PolarDay' -and $p.IsLight) '地理北极不除零'
$f=Config 'Fixed'
foreach($sample in @(@('06:59:59',$false),@('07:00:00',$true),@('18:59:59',$true),@('19:00:00',$false))) {
    $p=Plan $f ('2026-06-21T'+$sample[0]+'Z') 'UTC'
    Assert ($p.IsLight -eq $sample[1]) "固定时间边界 $($sample[0])"
}
$f.LightTime='19:00';$f.DarkTime='07:00'
foreach($sample in @(@('00:00:00',$true),@('07:00:00',$false),@('18:59:59',$false),@('19:00:00',$true))) {
    $p=Plan $f ('2026-06-21T'+$sample[0]+'Z') 'UTC'
    Assert ($p.IsLight -eq $sample[1]) "跨午夜边界 $($sample[0])"
}
foreach($bad in @((Config 'Solar' 91 0),(Config 'Solar' 0 181),(Config 'Solar' $null 0),(Config 'Solar' ([double]::NaN) 0))) {
    $encoded=[Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes(($bad|ConvertTo-Json -Compress)))
    $caught=$false;try { Read-Config ('AutoTheme/v1:'+$encoded)|Out-Null } catch { $caught=$true }
    Assert $caught '拒绝非法或缺失经纬度'
}
$bad=Config 'Fixed';$bad.DarkTime=$bad.LightTime
$encoded=[Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes(($bad|ConvertTo-Json -Compress)))
$caught=$false;try { Read-Config ('AutoTheme/v1:'+$encoded)|Out-Null } catch { $caught=$true }
Assert $caught '拒绝相同切换时间'
$encoded=[Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes(($c|ConvertTo-Json -Compress)))
$decoded=Read-Config ('AutoTheme/v1:'+$encoded)
Assert ($decoded.Country -eq '中国' -and $decoded.Latitude -eq 39.9042) '中文配置往返'
$exe=Join-Path $PSScriptRoot 'dist\AutoTheme.exe'
function Run-Exe([string]$argument) {
    $start=New-Object Diagnostics.ProcessStartInfo
    $start.FileName=$exe;$start.Arguments=$argument;$start.UseShellExecute=$false;$start.CreateNoWindow=$true
    $start.RedirectStandardOutput=$true;$start.RedirectStandardError=$true
    $process=New-Object Diagnostics.Process;$process.StartInfo=$start
    try {
        [void]$process.Start()
        $output=$process.StandardOutput.ReadToEndAsync();$stderr=$process.StandardError.ReadToEndAsync()
        if(!$process.WaitForExit(60000)){$process.Kill();throw 'EXE测试超时。'}
        [Threading.Tasks.Task]::WaitAll(@($output,$stderr))
        if($process.ExitCode-ne 0){throw ($stderr.Result+$output.Result)}
        Write-Output $output.Result.Trim()
    } finally {$process.Dispose()}
}
if (!$AlgorithmOnly) {
    Run-Exe '--self-test'
    Run-Exe ('--render-ui "' + (Join-Path $PSScriptRoot 'gui-preview.png') + '"')
    if($ValidateWindowsXml){Run-Exe '--validate-task'}
    if($IntegrationSettings){Run-Exe '--integration-settings'}
    if($LiveLocation){Run-Exe '--location-check';Run-Exe '--ip-check'}
    Write-Output "通过 $script:checks 项离线算法与输入检查，以及 EXE、GUI 布局检查。只读测试不修改主题、不注册任务、不联网定位。"
} else {
    Write-Output "通过 $script:checks 项离线算法与输入检查（CI 模式，不启动 GUI、不依赖定位接口、不注册任务、不修改主题、不联网）。"
}
if($IntegrationSettings){Write-Output '另已完成授权的隔离设置流程测试，测试任务已删除，原主题已恢复。'}
if($LiveLocation){Write-Output '另已完成授权的定位联网实测；未发送坐标到地图服务，未写入主题切换设置。'}
