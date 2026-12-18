param([switch]$LibraryOnly,[switch]$Preview,[string]$ConfigBase64,[string]$TaskName,[string]$NowUtc,[string]$TimeZoneId)
$ErrorActionPreference='Stop'
$inv=[Globalization.CultureInfo]::InvariantCulture
function Read-Config([string]$text){
    if(!$text.StartsWith('AutoTheme/v1:')){throw '不是本软件的任务配置。'}
    $c=[Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($text.Substring(13)))|ConvertFrom-Json
    if($c.Version -ne 1 -or $c.Mode -notin @('Solar','Fixed')){throw '配置版本或模式无效。'}
    foreach($s in @($c.LightTime,$c.DarkTime)){
        if($s -notmatch '^([01][0-9]|2[0-3]):[0-5][0-9]$'){throw '时间格式必须为 HH:mm。'}
    }
    if($c.LightTime -eq $c.DarkTime){throw '浅色和深色时间不能相同。'}
    if($c.Mode -eq 'Solar'){
        if($null -eq $c.Latitude -or $null -eq $c.Longitude){throw '请先填写经纬度。'}
        $a=[double]$c.Latitude;$b=[double]$c.Longitude
        if([double]::IsNaN($a)-or [double]::IsInfinity($a)-or [math]::Abs($a)-gt 90-or [double]::IsNaN($b)-or [double]::IsInfinity($b)-or [math]::Abs($b)-gt 180){throw '经纬度超出范围。'}
    }
    return $c
}
function Get-SolarTerms([datetime]$utc){
    $days=365;if([datetime]::IsLeapYear($utc.Year)){$days=366}
    $g=2*[math]::PI/$days*($utc.DayOfYear-1+($utc.TimeOfDay.TotalHours-12)/24)
    $eq=229.18*(0.000075+0.001868*[math]::Cos($g)-0.032077*[math]::Sin($g)-0.014615*[math]::Cos(2*$g)-0.040849*[math]::Sin(2*$g))
    $dec=0.006918-0.399912*[math]::Cos($g)+0.070257*[math]::Sin($g)-0.006758*[math]::Cos(2*$g)+0.000907*[math]::Sin(2*$g)-0.002697*[math]::Cos(3*$g)+0.00148*[math]::Sin(3*$g)
    return @($eq,$dec)
}
function Get-SunEvent([datetime]$day,[double]$lat,[double]$lon,[bool]$rise){
    $r=[math]::PI/180;$p=$lat*$r
    $m=720-4*$lon
    for($i=0;$i -lt 4;$i++){
        $v=Get-SolarTerms ($day.AddMinutes($m))
        $den=[math]::Cos($p)*[math]::Cos($v[1])
        if([math]::Abs($den)-lt 1e-12){
            $height=[math]::Sin($p)*[math]::Sin($v[1])
            $state='PolarNight';if($height -gt [math]::Cos(90.833*$r)){$state='PolarDay'}
            return @{State=$state;Utc=$null}
        }
        $cos=([math]::Cos(90.833*$r)-[math]::Sin($p)*[math]::Sin($v[1]))/$den
        if($cos -gt 1){return @{State='PolarNight';Utc=$null}}
        if($cos -lt -1){return @{State='PolarDay';Utc=$null}}
        $angle=[math]::Acos($cos)/$r
        $m=720-4*$lon-$v[0];if($rise){$m-=4*$angle}else{$m+=4*$angle}
    }
    return @{State='Normal';Utc=$day.AddMinutes($m)}
}
function Get-Plan($c,[datetime]$utc,[TimeZoneInfo]$zone){
    $local=[TimeZoneInfo]::ConvertTimeFromUtc($utc,$zone)
    $out=@{IsLight=$false;LightTime=$c.LightTime;DarkTime=$c.DarkTime;Polar='';NextRiseUtc=$null;NextSetUtc=$null;LocalDate=$local.ToString('yyyy-MM-dd');TimeZone=$zone.DisplayName}
    if($c.Mode -eq 'Fixed'){
        $l=[datetime]::ParseExact($c.LightTime,'HH:mm',$inv).TimeOfDay
        $d=[datetime]::ParseExact($c.DarkTime,'HH:mm',$inv).TimeOfDay
        $t=$local.TimeOfDay
        if($l -lt $d){$out.IsLight=($t -ge $l -and $t -lt $d)}else{$out.IsLight=($t -ge $l -or $t -lt $d)}
        return [pscustomobject]$out
    }
    $events=@();$today=@()
    $base=[datetime]::SpecifyKind($local.Date,[DateTimeKind]::Utc)
    foreach($offset in -2..2){
        foreach($rise in @($true,$false)){
            $e=Get-SunEvent ($base.AddDays($offset)) $c.Latitude $c.Longitude $rise
            if($e.Utc){
                $e.Local=[TimeZoneInfo]::ConvertTimeFromUtc($e.Utc,$zone);$e.Rise=$rise
                $events+=,$e
                if($e.Local.Date -eq $local.Date){$today+=,$e}
            }
        }
    }
    $events=@($events|Sort-Object {$_.Utc})
    $past=@($events|Where-Object {$_.Utc -le $utc})
    if($past.Count){$out.IsLight=$past[-1].Rise}
    $out.LightTime='--';$out.DarkTime='--'
    foreach($e in $today){if($e.Rise){$out.LightTime=$e.Local.ToString('HH:mm')}else{$out.DarkTime=$e.Local.ToString('HH:mm')}}
    if(!$today.Count){
        $noon=Get-SunEvent $base $c.Latitude $c.Longitude $true
        if($noon.State -ne 'Normal'){$out.Polar=$noon.State;$out.IsLight=($noon.State -eq 'PolarDay')}
    }
    foreach($e in $events){
        if($e.Utc -le $utc){continue}
        if($e.Rise -and !$out.NextRiseUtc){$out.NextRiseUtc=$e.Utc.ToString('o')}
        if(!$e.Rise -and !$out.NextSetUtc){$out.NextSetUtc=$e.Utc.ToString('o')}
    }
    return [pscustomobject]$out
}
function Set-Theme([bool]$light){
    $p='HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize';$n=[int]$light
    $before=Get-ItemProperty $p -ErrorAction SilentlyContinue
    if($null -ne $before -and $before.AppsUseLightTheme -eq $n -and $before.SystemUsesLightTheme -eq $n){return}
    if(!(Test-Path $p)){New-Item $p -Force|Out-Null}
    foreach($name in @('AppsUseLightTheme','SystemUsesLightTheme')){New-ItemProperty $p -Name $name -Value $n -PropertyType DWord -Force|Out-Null}
    Add-Type 'using System;using System.Runtime.InteropServices;public static class AutoThemeNative{[DllImport("user32.dll",CharSet=CharSet.Unicode)]public static extern IntPtr SendMessageTimeout(IntPtr w,uint m,IntPtr p,string s,uint f,uint t,out IntPtr r);}'
    $r=[IntPtr]::Zero
    [void][AutoThemeNative]::SendMessageTimeout([IntPtr]65535,26,[IntPtr]::Zero,'ImmersiveColorSet',2,1000,[ref]$r)
}
if($LibraryOnly){return}
$utc=[datetime]::UtcNow
if($NowUtc){$utc=[datetime]::Parse($NowUtc,$inv,[Globalization.DateTimeStyles]::RoundtripKind).ToUniversalTime()}
$zone=[TimeZoneInfo]::Local
if($TimeZoneId){$zone=[TimeZoneInfo]::FindSystemTimeZoneById($TimeZoneId)}
if($Preview){
    $c=Read-Config ('AutoTheme/v1:'+$ConfigBase64)
    Get-Plan $c $utc $zone|ConvertTo-Json -Compress
    return
}
if($TaskName -notmatch '^AutoTheme(-Test)?-S-1-[0-9-]+$'){throw '任务名称无效。'}
$sid=[Security.Principal.WindowsIdentity]::GetCurrent().User.Value
if($TaskName -notin @("AutoTheme-$sid","AutoTheme-Test-$sid")){throw '不能操作其他用户的任务。'}
$svc=New-Object -ComObject Schedule.Service;$svc.Connect()
$folder=$svc.GetFolder('\');$task=$folder.GetTask($TaskName)
if(!$task.Enabled){return}
$def=$task.Definition;$text=$def.RegistrationInfo.Description
$c=Read-Config $text
if($c.Mode -eq 'Solar'){
    $plan=Get-Plan $c ([datetime]::UtcNow) ([TimeZoneInfo]::Local)
    for($i=$def.Triggers.Count;$i -ge 1;$i--){if($def.Triggers.Item($i).Id -in @('Sunrise','Sunset')){$def.Triggers.Remove($i)}}
    foreach($pair in @(@('Sunrise',$plan.NextRiseUtc),@('Sunset',$plan.NextSetUtc))){
        if($pair[1]){
            $trigger=$def.Triggers.Create(1);$trigger.Id=$pair[0]
            $trigger.StartBoundary=$pair[1];$trigger.Enabled=$true
        }
    }
    # 写回前检查配置，避免旧实例覆盖用户刚保存的新设置。
    if($folder.GetTask($TaskName).Definition.RegistrationInfo.Description -ne $text){return}
    $folder.RegisterTaskDefinition($TaskName,$def,6,$sid,$null,3,$null)|Out-Null
}
# 删除任务会停止实例；再次核对状态，避免已关闭的任务继续切换。
$check=$folder.GetTask($TaskName)
if(!$check.Enabled -or $check.Definition.RegistrationInfo.Description -ne $text){return}
$plan=Get-Plan $c ([datetime]::UtcNow) ([TimeZoneInfo]::Local)
Set-Theme $plan.IsLight
