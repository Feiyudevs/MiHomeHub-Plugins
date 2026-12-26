#!/usr/bin/env pwsh
#requires -Version 7
<#
.SYNOPSIS
  打包所有正式插件（plugins/ 下非 _ 开头的目录），生成 metadata.json。
.DESCRIPTION
  默认主推 JS 插件：直接把 manifest.json + 入口脚本 + README + LICENSE 打成 .mhplugin（无需编译）。
  C# 插件（runtime=csharp 或未写 runtime 且带 assembly）仍沿用 dotnet publish。
.OUTPUTS
  artifacts/packages/<id>-<version>.mhplugin 与 artifacts/packages/metadata.json
  .mhplugin 是 zip 结构的插件包，既可用于上架发布，也可以直接发给别人在 MiHomeHub「插件 → 从文件安装」里安装。
#>
[CmdletBinding()]
param(
    [string]$Root = (Split-Path -Parent $PSScriptRoot),
    [string]$OutputDir = (Join-Path $Root 'artifacts/packages')
)

$ErrorActionPreference = 'Stop'

if (Test-Path $OutputDir) { Remove-Item $OutputDir -Recurse -Force }
New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null

$pluginsDir = Join-Path $Root 'plugins'
$metas = [System.Collections.Generic.List[object]]::new()

foreach ($dir in Get-ChildItem $pluginsDir -Directory | Sort-Object Name) {
    if ($dir.Name.StartsWith('_')) { continue }   # _ 前缀：示例 / 草稿，不打包不上架
    $manifestPath = Join-Path $dir.FullName 'manifest.json'
    if (-not (Test-Path $manifestPath)) { throw "plugins/$($dir.Name) 缺少 manifest.json" }
    $m = Get-Content -Raw -Encoding UTF8 $manifestPath | ConvertFrom-Json
    $runtimeRaw = if ($m.PSObject.Properties.Name -contains 'runtime') { [string]$m.runtime } else { '' }
    $isJs = ($runtimeRaw -eq 'js') -or ($runtimeRaw -eq '' -and [string]::IsNullOrWhiteSpace([string]$m.assembly) -and ([string]$m.entry) -match '\.js$')

    $staging = Join-Path $OutputDir "staging-$($m.id)"
    New-Item -ItemType Directory -Force -Path $staging | Out-Null
    if ($isJs) {
        Write-Host "pack   $($m.id) $($m.version) (js)"
        $entry = ([string]$m.entry -replace '\\', '/')
        if ([string]::IsNullOrWhiteSpace($entry) -or $entry -notmatch '\.js$' -or $entry -match '^[\\/]' -or $entry -match '(^|[\\/])\.\.([\\/]|$)') {
            throw "插件 $($m.id) 的 entry 不是合法的 .js 路径：$($m.entry)"
        }
        $srcScript = Join-Path $dir.FullName $entry
        if (-not (Test-Path $srcScript)) { throw "插件 $($m.id) 缺少入口脚本 $entry" }
        $destScript = Join-Path $staging $entry
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $destScript) | Out-Null
        Copy-Item $srcScript $destScript -Force
        Copy-Item $manifestPath (Join-Path $staging 'manifest.json') -Force
        Copy-Item (Join-Path $dir.FullName 'README.md') (Join-Path $staging 'README.md') -Force
        Copy-Item (Join-Path $Root 'LICENSE') (Join-Path $staging 'LICENSE') -Force
        $icon = Join-Path $dir.FullName 'icon.png'
        if (Test-Path $icon) { Copy-Item $icon (Join-Path $staging 'icon.png') -Force }
    } else {
        $csproj = Get-ChildItem $dir.FullName -Recurse -Filter *.csproj -File |
            Where-Object { $_.FullName -notmatch '[\\/](obj|bin)[\\/]' } |
            Select-Object -First 1
        if (-not $csproj) { throw "plugins/$($dir.Name) 没有 .csproj" }

        Write-Host "build  $($m.id) $($m.version) (csharp)"
        & dotnet publish $csproj.FullName -c Release -o $staging --nologo -v q
        if ($LASTEXITCODE -ne 0) { throw "插件 $($m.id) 发布失败" }

        # SDK 由宿主提供，不打进包；调试符号与文档文件不要
        Get-ChildItem $staging -File |
            Where-Object {
                $_.Name -eq 'MiHomeHub.Plugin.Sdk.dll' -or
                $_.Name -like '*.runtimeconfig.json' -or
                $_.Extension -in @('.pdb', '.xml')
            } |
            Remove-Item -Force

        Copy-Item $manifestPath (Join-Path $staging 'manifest.json') -Force
        Copy-Item (Join-Path $dir.FullName 'README.md') (Join-Path $staging 'README.md') -Force
        Copy-Item (Join-Path $Root 'LICENSE') (Join-Path $staging 'LICENSE') -Force
        $icon = Join-Path $dir.FullName 'icon.png'
        if (Test-Path $icon) { Copy-Item $icon (Join-Path $staging 'icon.png') -Force }

        if (-not (Test-Path (Join-Path $staging $m.assembly))) {
            throw "插件 $($m.id) 产物缺少 $($m.assembly)"
        }
    }

    $fileName = "$($m.id)-$($m.version).mhplugin"
    $zipPath = Join-Path $OutputDir $fileName
    # Compress-Archive 只认 .zip 后缀：先打 zip 再改成 .mhplugin
    $tmpZip = Join-Path $OutputDir "$($m.id)-$($m.version).tmp.zip"
    Compress-Archive -Path (Join-Path $staging '*') -DestinationPath $tmpZip -Force
    Move-Item $tmpZip $zipPath -Force
    Remove-Item $staging -Recurse -Force

    $hash = (Get-FileHash $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
    $size = (Get-Item $zipPath).Length
    $metas.Add([ordered]@{
        id        = $m.id
        version   = $m.version
        runtime   = if ($isJs) { 'js' } else { 'csharp' }
        tag       = "$($m.id)-v$($m.version)"
        fileName  = $fileName
        zipPath   = $zipPath
        sha256    = $hash
        size      = $size
    })
    Write-Host "  ->   $fileName  ($size bytes)  sha256=$hash"
}

$metaPath = Join-Path $OutputDir 'metadata.json'
$json = ConvertTo-Json -InputObject @($metas) -Depth 6
[IO.File]::WriteAllText($metaPath, $json + "`n", [Text.UTF8Encoding]::new($false))
Write-Host "打包完成：$($metas.Count) 个插件，清单 $metaPath"