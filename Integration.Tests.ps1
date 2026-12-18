param([ValidateSet('Prepare','RunSolar','RunFixed','Cleanup')][string]$Stage)
$ErrorActionPreference='Stop'
$sid=[Security.Principal.WindowsIdentity]::GetCurrent().User.Value
$name="AutoTheme-Test-$sid"
$dir=Join-Path $PSScriptRoot 'test-output'
$snapshotFile=Join-Path $dir 'original-theme.json'
$svc=New-Object -ComObject Schedule.Service;$svc.Connect();$folder=$svc.GetFolder('\')
function Find-Test {
    try { return $folder.GetTask($name) }
    catch { if($_.Exception.HResult -eq -2147024894 -or $_.Exception.InnerException.HResult -eq -2147024894){return $null};throw }
}
function Check-Test($task) {
    $text=$task.Definition.RegistrationInfo.Description
    if(!$text.StartsWith('AutoTheme/v1:')){throw '拒绝操作非本软件的测试任务。'}
    $c=[Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($text.Substring(13)))|ConvertFrom-Json
    if($c.Country -ne '测试坐标（非本机位置）'){throw '同名任务不是本轮隔离测试，未修改。'}
}
function Stop-Test($task) {
    $task.Enabled=$false;$task.Stop(0)
    $watch=[Diagnostics.Stopwatch]::StartNew()
    while($task.State -in @(2,4)) {if($watch.Elapsed.TotalSeconds-gt 15){throw '测试任务无法停止。'};Start-Sleep -Milliseconds 100}
}
function Run-Test {
    $task=$folder.GetTask($name);Check-Test $task
    $before=$task.LastRunTime
    $running=$task.Run($null);$watch=[Diagnostics.Stopwatch]::StartNew()
    do {
        Start-Sleep -Milliseconds 200
        $current=$folder.GetTask($name)
        if($watch.Elapsed.TotalSeconds-gt 60){throw '真实任务执行超时。'}
    } while($current.LastRunTime -le $before -or $current.State -in @(2,4))
    if($current.LastTaskResult-ne 0){throw ('任务执行失败：0x{0:X8}' -f $current.LastTaskResult)}
    $p=Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize'
    if($p.AppsUseLightTheme -notin @(0,1) -or $p.AppsUseLightTheme-ne $p.SystemUsesLightTheme){throw '切换后的应用／系统主题不一致。'}
    Write-Host "真实任务执行成功，应用和系统主题=$($p.AppsUseLightTheme)。"
    return $current
}
if($Stage-eq 'Prepare') {
    if(Find-Test){throw '已有同名测试任务，未覆盖。'}
    if(Test-Path $snapshotFile){throw '存在未清理的测试快照，请先执行 Cleanup。'}
    [void](New-Item -ItemType Directory -Path $dir -Force)
    $key=[Microsoft.Win32.Registry]::CurrentUser.OpenSubKey('Software\Microsoft\Windows\CurrentVersion\Themes\Personalize')
    try {
        $apps=$null;$system=$null
        if($key){$apps=$key.GetValue('AppsUseLightTheme');$system=$key.GetValue('SystemUsesLightTheme')}
        foreach($value in @($apps,$system)){if($null-ne $value -and $value -notin @(0,1)){throw '原始主题值无效，未开始测试。'}}
        @{Sid=$sid;Apps=$apps;System=$system}|ConvertTo-Json|Set-Content $snapshotFile -Encoding UTF8
    } finally {if($key){$key.Dispose()}}
    # 从内存加载 EXE，完成任务定义后可删除磁盘上的 EXE。
    [void][Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Join-Path $PSScriptRoot 'dist\AutoTheme.exe')))
    $c=New-Object AutoTheme.AppConfig
    $c.Country='测试坐标（非本机位置）';$c.Latitude=39.9042;$c.Longitude=116.4074
    $c.HasOriginalTheme=$true;$c.OriginalApps=$apps;$c.OriginalSystem=$system
    foreach($mode in @('Solar','Fixed')) {
        $c.Mode=$mode
        [xml]$xml=[AutoTheme.TaskSchedulerService]::BuildTaskXml($c,$name,$sid)
        $ns=New-Object Xml.XmlNamespaceManager($xml.NameTable);$ns.AddNamespace('t',$xml.DocumentElement.NamespaceURI)
        # 临时测试只手动启动，不保留系统事件或固定时间触发器。
        $triggers=$xml.SelectSingleNode('/t:Task/t:Triggers',$ns)
        while($triggers.HasChildNodes){[void]$triggers.RemoveChild($triggers.FirstChild)}
        $xml.Save((Join-Path $dir ("test-$mode.xml")))
        if($mode-eq 'Solar'){[void]$folder.RegisterTask($name,$xml.OuterXml,6,$sid,$null,3,$null)}
    }
    Write-Output '已创建隔离任务（尚未执行），主题快照已保存。可以删除 EXE 后继续 RunSolar。'
    return
}
if(!(Test-Path $snapshotFile)){throw '未找到本轮测试快照。'}
$snapshot=Get-Content $snapshotFile -Raw -Encoding UTF8|ConvertFrom-Json
if($snapshot.Sid-ne $sid){throw '测试快照不属于当前用户。'}
if($Stage-eq 'RunSolar') {
    if(Test-Path (Join-Path $PSScriptRoot 'dist\AutoTheme.exe')){throw '请先通过安全文件工具删除测试用 EXE，再验证独立执行。'}
    $task=Run-Test
    $ids=@();foreach($trigger in $task.Definition.Triggers){$ids+=,$trigger.Id}
    if('Sunrise'-notin $ids -or 'Sunset'-notin $ids){throw '太阳模式未生成下一次日出／日落触发器。'}
    Write-Output 'EXE 不存在时，内嵌脚本仍完成主题切换，并写入下一次日出、日落触发器。'
    return
}
if($Stage-eq 'RunFixed') {
    $task=$folder.GetTask($name);Check-Test $task;Stop-Test $task
    [xml]$xml=Get-Content (Join-Path $dir 'test-Fixed.xml') -Raw -Encoding UTF8
    [void]$folder.RegisterTask($name,$xml.OuterXml,6,$sid,$null,3,$null)
    [void](Run-Test)
    Write-Output 'EXE 不存在时，固定模式也正常执行。'
    return
}
$task=Find-Test
if($task){Check-Test $task;Stop-Test $task;$folder.DeleteTask($name,0)}
$key=[Microsoft.Win32.Registry]::CurrentUser.CreateSubKey('Software\Microsoft\Windows\CurrentVersion\Themes\Personalize')
try {
    foreach($pair in @(@('AppsUseLightTheme',$snapshot.Apps),@('SystemUsesLightTheme',$snapshot.System))) {
        if($null-eq $pair[1]){$key.DeleteValue($pair[0],$false)}else{$key.SetValue($pair[0],[int]$pair[1],[Microsoft.Win32.RegistryValueKind]::DWord)}
    }
} finally {$key.Dispose()}
Add-Type 'using System;using System.Runtime.InteropServices;public static class IntegrationThemeNative{[DllImport("user32.dll",CharSet=CharSet.Unicode)]public static extern IntPtr SendMessageTimeout(IntPtr w,uint m,IntPtr p,string s,uint f,uint t,out IntPtr r);}'
$r=[IntPtr]::Zero
[void][IntegrationThemeNative]::SendMessageTimeout([IntPtr]65535,26,[IntPtr]::Zero,'ImmersiveColorSet',2,1000,[ref]$r)
if(Find-Test){throw '测试任务未清理。'}
$check=Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize'
if($check.AppsUseLightTheme-ne $snapshot.Apps -or $check.SystemUsesLightTheme-ne $snapshot.System){throw '原始主题恢复校验失败。'}
Write-Output '已删除隔离测试任务，原始系统与应用主题均已恢复并验证。未启用正式计划。'
