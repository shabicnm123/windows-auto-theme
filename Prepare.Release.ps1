param(
    [ValidatePattern('^\d+\.\d+\.\d+(-[A-Za-z0-9]+(\.[A-Za-z0-9]+)*)?$')]
    [string]$Version = '0.1.0',
    [switch]$DesktopTests
)
$ErrorActionPreference = 'Stop'

# 明确列举源码，不将本机截图、定位结果、任务导出或缓存混入发布包。
$sourceFiles = @(
    'Program.cs', 'MainForm.cs', 'AppConfig.cs', 'LocationProvider.cs', 'TaskSchedulerService.cs',
    'Worker.ps1', 'build.ps1', 'Tests.ps1', 'Integration.Tests.ps1', 'Prepare.Release.ps1',
    'Resources/SponsorWechat.png',
    'README.md', 'LICENSE', 'ASSET_NOTICE.md', 'CHANGELOG.md', 'CONTRIBUTING.md', 'SECURITY.md', '.gitignore',
    'docs/PRIVACY.md', 'docs/PUBLISHING.md', 'docs/RELEASE_NOTES.md',
    '.github/ISSUE_TEMPLATE/bug_report.yml', '.github/ISSUE_TEMPLATE/feature_request.yml',
    '.github/PULL_REQUEST_TEMPLATE.md', '.github/workflows/ci.yml'
)
foreach ($relative in $sourceFiles) {
    $file = Join-Path $PSScriptRoot $relative
    if (!(Test-Path -LiteralPath $file -PathType Leaf)) { throw "发布白名单文件缺失：$relative" }
    if ($relative.EndsWith('.ps1')) {
        $tokens = $null; $parseErrors = $null
        [void][Management.Automation.Language.Parser]::ParseFile($file, [ref]$tokens, [ref]$parseErrors)
        if ($parseErrors.Count) { throw ($parseErrors | Out-String) }
    }
    if ($relative.EndsWith('.md')) {
        $text = [IO.File]::ReadAllText($file, [Text.Encoding]::UTF8)
        foreach ($match in [regex]::Matches($text, '\[[^\]]+\]\(([^)]+)\)')) {
            $link = $match.Groups[1].Value
            if ($link -match '^(https?://|#)') { continue }
            $destination = Join-Path ([IO.Path]::GetDirectoryName($file)) ($link.Split('#')[0])
            if (!(Test-Path -LiteralPath $destination)) { throw "文档链接失效：$relative → $link" }
        }
    }
}
$target = Join-Path $PSScriptRoot ("release\$Version")
if (Test-Path -LiteralPath $target) { throw "发布目录已存在，未覆盖：$target。请检查已有产物或使用新的版本号。" }

& (Join-Path $PSScriptRoot 'build.ps1')
if ($DesktopTests) {
    & (Join-Path $PSScriptRoot 'Tests.ps1') -ValidateWindowsXml
} else {
    & (Join-Path $PSScriptRoot 'Tests.ps1') -AlgorithmOnly
}

Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
[void][IO.Directory]::CreateDirectory($target)

function New-Package([string]$path, [string[]]$files, [string]$prefix = '') {
    $archive = [IO.Compression.ZipFile]::Open($path, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($relative in $files) {
            $name = $prefix + $relative.Replace('\', '/')
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, (Join-Path $PSScriptRoot $relative), $name, [IO.Compression.CompressionLevel]::Optimal)
        }
    } finally { $archive.Dispose() }
}

$sourceName = "AutoTheme-v$Version-source.zip"
$windowsName = "AutoTheme-v$Version-windows.zip"
New-Package (Join-Path $target $sourceName) $sourceFiles "AutoTheme-v$Version/"

# 发布 ZIP 中将 EXE 放在根目录，使用者无需资源文件；源码仍单独提供。
$archive = [IO.Compression.ZipFile]::Open((Join-Path $target $windowsName), [IO.Compression.ZipArchiveMode]::Create)
try {
    [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, (Join-Path $PSScriptRoot 'dist\AutoTheme.exe'), 'AutoTheme.exe', [IO.Compression.CompressionLevel]::Optimal)
    foreach ($relative in @('README.md', 'LICENSE', 'ASSET_NOTICE.md', 'CHANGELOG.md', 'CONTRIBUTING.md', 'SECURITY.md', 'docs/PRIVACY.md', 'docs/PUBLISHING.md', 'docs/RELEASE_NOTES.md')) {
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, (Join-Path $PSScriptRoot $relative), $relative, [IO.Compression.CompressionLevel]::Optimal)
    }
} finally { $archive.Dispose() }
[IO.File]::Copy((Join-Path $PSScriptRoot 'dist\AutoTheme.exe'), (Join-Path $target 'AutoTheme.exe'), $false)

# 重新读取两个压缩包，核对条目数量、白名单和每个文件的 SHA256。
function Test-Package([string]$path, [string[]]$files, [string]$prefix, [bool]$windows) {
    $archive = [IO.Compression.ZipFile]::OpenRead($path)
    try {
        if ($archive.Entries.Count -ne $files.Count) { throw "压缩包文件数量异常：$path" }
        foreach ($relative in $files) {
            $entry = $archive.GetEntry($prefix + $relative.Replace('\', '/'))
            if (!$entry) { throw "压缩包缺少文件：$relative" }
            $original = if ($windows -and $relative -eq 'AutoTheme.exe') { 'dist\AutoTheme.exe' } else { $relative }
            $stream = $entry.Open(); $sha = [Security.Cryptography.SHA256]::Create()
            try {
                $hash = [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-', '')
                if ($hash -ne (Get-FileHash -LiteralPath (Join-Path $PSScriptRoot $original) -Algorithm SHA256).Hash) { throw "压缩包文件不一致：$relative" }
            } finally { $stream.Dispose(); $sha.Dispose() }
        }
    } finally { $archive.Dispose() }
}
Test-Package (Join-Path $target $sourceName) $sourceFiles "AutoTheme-v$Version/" $false
Test-Package (Join-Path $target $windowsName) @('AutoTheme.exe', 'README.md', 'LICENSE', 'ASSET_NOTICE.md', 'CHANGELOG.md', 'CONTRIBUTING.md', 'SECURITY.md', 'docs/PRIVACY.md', 'docs/PUBLISHING.md', 'docs/RELEASE_NOTES.md') '' $true

$hashLines = foreach ($name in @('AutoTheme.exe', $windowsName, $sourceName)) {
    $hash = (Get-FileHash -LiteralPath (Join-Path $target $name) -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $name"
}
[IO.File]::WriteAllLines((Join-Path $target 'SHA256SUMS.txt'), [string[]]$hashLines, [Text.Encoding]::ASCII)
Write-Output "发布资料已生成：$target"
Write-Output "源码包包含 $($sourceFiles.Count) 个白名单文件，不含本机截图、用户配置或测试快照；压缩包逐文件 SHA256 校验通过。"
Write-Output '仅完成本地准备，未创建 GitHub 仓库、提交、推送或发布 Release。'
