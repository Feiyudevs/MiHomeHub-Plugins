#!/usr/bin/env pwsh
#requires -Version 7
<#
.SYNOPSIS
  编译并打包所有正式插件（plugins/ 下非 _ 开头的目录），生成 metadata.json。
.OUTPUTS
  artifacts/packages/<id>-<version>.zip 与 artifacts/packages/metadata.json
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

    $csproj = Get-ChildItem $dir.FullName -Recurse -Filter *.csproj -File |
        Where-Object { $_.FullName -notmatch '[\\/](obj|bin)[\\/]' } |
        Select-Object -First 1
    if (-not $csproj) { throw "plugins/$($dir.Name) 没有 .csproj" }

    $staging = Join-Path $OutputDir "staging-$($m.id)"
    Write-Host "build  $($m.id) $($m.version)"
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

    $fileName = "$($m.id)-$($m.version).zip"
    $zipPath = Join-Path $OutputDir $fileName
    Compress-Archive -Path (Join-Path $staging '*') -DestinationPath $zipPath -Force
    Remove-Item $staging -Recurse -Force

    $hash = (Get-FileHash $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
    $size = (Get-Item $zipPath).Length
    $metas.Add([ordered]@{
        id        = $m.id
        version   = $m.version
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