#!/usr/bin/env pwsh
#requires -Version 7
<#
.SYNOPSIS
  把打包好的插件 zip 发布到 GitHub Release（tag 形如 gree-v1.0.0）。已存在则覆盖同名资产。
.NOTES
  需要 gh CLI 与 GH_TOKEN / GITHUB_TOKEN（workflow 里用 github.token 即可）；本地演练加 -DryRun。
#>
[CmdletBinding()]
param(
    [string]$Root = (Split-Path -Parent $PSScriptRoot),
    [string]$Repo = 'Feiyudevs/MiHomeHub-Plugins',
    [string]$MetadataPath = (Join-Path $Root 'artifacts/packages/metadata.json'),
    [string]$TargetBranch = 'main',
    [switch]$DryRun
)

$ErrorActionPreference = 'Stop'
if (-not (Test-Path $MetadataPath)) { throw "找不到 $MetadataPath，先跑 tools/package.ps1" }
if (-not $DryRun -and -not (Get-Command gh -ErrorAction SilentlyContinue)) {
    throw "找不到 gh CLI；本机演练请加 -DryRun"
}

$metas = Get-Content -Raw -Encoding UTF8 $MetadataPath | ConvertFrom-Json

foreach ($meta in @($metas)) {
    $manifestPath = Join-Path $Root "plugins/$($meta.id)/manifest.json"
    $m = Get-Content -Raw -Encoding UTF8 $manifestPath | ConvertFrom-Json

    if ($DryRun) {
        Write-Host "[dry-run] release $($meta.tag) -> $($meta.zipPath)"
        continue
    }

    $existing = & gh release view $meta.tag --repo $Repo 2>$null
    if ($LASTEXITCODE -eq 0) {
        Write-Host "upload  $($meta.tag)（覆盖）"
        & gh release upload $meta.tag $meta.zipPath --repo $Repo --clobber
    } else {
        Write-Host "create  $($meta.tag)"
        $notes = "$($m.name) $($m.version)`n`n$($m.description)"
        & gh release create $meta.tag $meta.zipPath --repo $Repo `
            --title "$($m.name) $($m.version)" --notes $notes --target $TargetBranch
    }
    if ($LASTEXITCODE -ne 0) { throw "发布 $($meta.tag) 失败" }
}
Write-Host "Release 发布完成：$(@($metas).Count) 个插件"