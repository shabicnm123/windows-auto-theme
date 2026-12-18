param(
    [string]$SponsorImagePath
)
$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (!(Test-Path (Join-Path $framework 'csc.exe'))) { $framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319' }
$compiler = Join-Path $framework 'csc.exe'
if (!(Test-Path $compiler)) { throw '本机未找到 .NET Framework C# 编译器。' }
$worker = Join-Path $PSScriptRoot 'Worker.ps1'
$errors = $null; $tokens = $null
[void][Management.Automation.Language.Parser]::ParseFile($worker, [ref]$tokens, [ref]$errors)
if ($errors.Count) { throw ($errors | Out-String) }
# 构建时也验证内嵌命令长度，避免产出无法运行的任务动作。
$source = [IO.File]::ReadAllText($worker, [Text.Encoding]::UTF8)
$command = "[Console]::OutputEncoding=[Text.Encoding]::UTF8;`n& {`n" + $source + "`n} -TaskName 'AutoTheme-Test-S-1-5-21-4294967295-4294967295-4294967295-4294967295'"
$length = ([Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($command))).Length + 220
if ($length -gt 30000) { throw "内嵌任务命令过长：$length 字符。" }
$output = Join-Path $PSScriptRoot 'dist'
[void](New-Item -ItemType Directory -Path $output -Force)
$sponsor = Join-Path $PSScriptRoot 'Resources\SponsorWechat.png'
if ($SponsorImagePath) {
    if (!(Test-Path -LiteralPath $SponsorImagePath -PathType Leaf)) { throw '提供的微信赞助图片不存在。' }
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($sponsor))
    if ([IO.Path]::GetFullPath($SponsorImagePath) -ne $sponsor) { [IO.File]::Copy([IO.Path]::GetFullPath($SponsorImagePath), $sponsor, $true) }
    if ((Get-FileHash -LiteralPath $SponsorImagePath -Algorithm SHA256).Hash -ne (Get-FileHash -LiteralPath $sponsor -Algorithm SHA256).Hash) { throw '赞助图片复制校验失败。' }
}
if (!(Test-Path -LiteralPath $sponsor -PathType Leaf)) { throw '缺少 Resources\SponsorWechat.png，请用 -SponsorImagePath 指定原始微信赞助图片。' }
$files = @('Program.cs','MainForm.cs','AppConfig.cs','LocationProvider.cs','TaskSchedulerService.cs') | ForEach-Object { Join-Path $PSScriptRoot $_ }
$arguments = @('/nologo','/target:winexe','/platform:anycpu','/optimize+','/langversion:5','/codepage:65001','/utf8output',
    ('/out:' + (Join-Path $output 'AutoTheme.exe')),('/resource:' + $worker + ',AutoTheme.Worker.ps1'),
    ('/resource:' + $sponsor + ',AutoTheme.SponsorWechat.png'),
    '/reference:System.dll','/reference:System.Core.dll','/reference:System.Drawing.dll','/reference:System.Windows.Forms.dll',
    '/reference:System.Xml.dll','/reference:System.Xml.Linq.dll','/reference:System.Web.Extensions.dll','/reference:Microsoft.CSharp.dll',
    ('/reference:' + (Join-Path $framework 'System.Device.dll'))) + $files
& $compiler @arguments
if ($LASTEXITCODE -ne 0) { throw "编译失败，退出码 $LASTEXITCODE。" }
$exe = Get-Item (Join-Path $output 'AutoTheme.exe')
$assembly = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($exe.FullName))
$stream = $assembly.GetManifestResourceStream('AutoTheme.SponsorWechat.png')
if (!$stream) { throw 'EXE 缺少内嵌赞助图片。' }
$sha = [Security.Cryptography.SHA256]::Create()
try {
    $embeddedHash = [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-', '')
    if ($embeddedHash -ne (Get-FileHash -LiteralPath $sponsor -Algorithm SHA256).Hash) { throw 'EXE 内嵌图片与原图不一致。' }
} finally { $stream.Dispose(); $sha.Dispose() }
Write-Output '微信赞助二维码已原样嵌入 EXE，通过 SHA256 校验；运行时无需外部图片或网络。'
Write-Output ('构建成功：{0}，{1:N1} KB；任务命令预估上限 {2} 字符。' -f $exe.FullName, ($exe.Length / 1KB), $length)
