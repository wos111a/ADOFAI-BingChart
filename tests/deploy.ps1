# 已编译的发行文件使用同一份清单打包和部署，不整目录覆盖玩家的安装。
[CmdletBinding()]
param(
    [string]$GameDir = $env:BINGCHART_GAME,
    [string]$Output,
    [switch]$PackageOnly
)
$ErrorActionPreference = 'Stop'
if (!$GameDir) { $GameDir = 'D:\SteamLibrary\steamapps\common\A Dance of Fire and Ice' }
$mod = Split-Path -Parent $PSScriptRoot
$manifest = Get-Content -LiteralPath "$mod\Info.json" -Encoding UTF8 -Raw | ConvertFrom-Json
if ($manifest.Id -ne 'BingChart' -or $manifest.Version -notmatch '^\d+\.\d+(\.\d+)?$') { throw '请检查 Info.json' }
$version = $manifest.Version
if (!$Output) { $Output = Join-Path (Split-Path -Parent $mod) "冰谱-v$version" }
$files = @('Info.json','BingChart.dll','README.md','安装说明.md','CHANGELOG.md','audio\冰.wav','ui\CREDITS.txt','ui\Apache-2.0.txt')
$files += @(Get-ChildItem -LiteralPath "$mod\ui" -File -Filter '*.png' | ForEach-Object { 'ui\' + $_.Name })
$assembly = [Reflection.AssemblyName]::GetAssemblyName("$mod\BingChart.dll")
$expected = if ($version.Split('.').Count -eq 2) { "$version.0" } else { $version }
if ($assembly.Version.ToString(3) -ne $expected) { throw '请先编译对应版本的 DLL' }
foreach ($file in $files) {
    if (!(Test-Path -LiteralPath "$mod\$file" -PathType Leaf)) { throw "缺少 $file" }
}
$null = New-Item -ItemType Directory -Path $Output -Force
$archive = Join-Path $Output "冰谱Mod-v$version.zip"
Add-Type -AssemblyName System.IO.Compression.FileSystem
$tmp = Join-Path $Output ("pack-" + [Guid]::NewGuid().ToString('N') + '.zip')
$zip = [IO.Compression.ZipFile]::Open($tmp, [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($file in $files) {
        $item = '冰谱Mod/' + $file.Replace('\','/')
        $null = [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, "$mod\$file", $item)
    }
} finally { $zip.Dispose() }
$zip = [IO.Compression.ZipFile]::OpenRead($tmp)
try {
    if ($zip.Entries.Count -ne $files.Count) { throw '包内文件数不一致' }
    foreach ($file in $files) {
        $entry = $zip.GetEntry('冰谱Mod/' + $file.Replace('\','/'))
        $stream = $entry.Open()
        try { $digest = (Get-FileHash -InputStream $stream -Algorithm SHA256).Hash }
        finally { $stream.Dispose() }
        if ($digest -ne (Get-FileHash -LiteralPath "$mod\$file").Hash) { throw "压缩包校验失败 $file" }
    }
} finally { $zip.Dispose() }
Move-Item -LiteralPath $tmp -Destination $archive -Force
Write-Host "已验证安装包 $archive"
if ($PackageOnly) { return }

if (Get-Process -Name 'A Dance of Fire and Ice' -ErrorAction SilentlyContinue) { throw '请退出游戏再部署。' }
if (!(Test-Path -LiteralPath "$GameDir\A Dance of Fire and Ice_Data\Managed" -PathType Container)) { throw '游戏路径不正确' }
$target = Join-Path $GameDir 'Mods\冰谱Mod'
if (Test-Path -LiteralPath "$target\Info.json") {
    $installed = Get-Content -LiteralPath "$target\Info.json" -Encoding UTF8 -Raw | ConvertFrom-Json
    if ($installed.Id -ne 'BingChart') { throw '目标目录包含其他 Mod' }
}
$backup = Join-Path $Output ('本机备份\' + (Get-Date -Format 'yyyyMMdd-HHmmss-fff') + '\冰谱Mod')
foreach ($root in @($backup,$target)) {
    foreach ($sub in @('audio','ui')) { $null = New-Item -ItemType Directory -Path "$root\$sub" -Force }
}
$config = Join-Path $target 'config.json'
if (Test-Path -LiteralPath $config) { $before = (Get-FileHash -LiteralPath $config).Hash }
foreach ($file in $files) {
    if (Test-Path -LiteralPath "$target\$file" -PathType Leaf) {
        Copy-Item -LiteralPath "$target\$file" -Destination "$backup\$file"
    }
}
Write-Host "已保留原版 $backup"
try {
    foreach ($file in $files) {
        Copy-Item -LiteralPath "$mod\$file" -Destination "$target\$file" -Force
        if ((Get-FileHash -LiteralPath "$mod\$file").Hash -ne (Get-FileHash -LiteralPath "$target\$file").Hash) {
            throw "部署校验失败 $file"
        }
    }
    foreach ($cache in Get-ChildItem -LiteralPath $target -File -Filter 'BingChart.dll.*.cache') {
        Move-Item -LiteralPath $cache.FullName -Destination (Join-Path $backup $cache.Name)
    }
    if ($before -and $before -ne (Get-FileHash -LiteralPath $config).Hash) { throw '玩家配置在部署期间发生变化' }
} catch {
    foreach ($file in $files) {
        if (Test-Path -LiteralPath "$backup\$file" -PathType Leaf) {
            Copy-Item -LiteralPath "$backup\$file" -Destination "$target\$file" -Force
        }
    }
    throw
}
Write-Host "已核对 $($files.Count) 个文件，保留玩家配置 $target"
