#!/usr/bin/env pwsh
#requires -Version 7
<#
.SYNOPSIS
  根据打包结果重写 index.json（保留 revoked 与已发布条目的 releasedAt）。
#>
[CmdletBinding()]
param(
    [string]$Root = (Split-Path -Parent $PSScriptRoot),
    [string]$Repo = 'Feiyudevs/MiHomeHub-Plugins',
    [string]$MetadataPath = (Join-Path $Root 'artifacts/packages/metadata.json')
)

$ErrorActionPreference = 'Stop'
if (-not (Test-Path $MetadataPath)) { throw "找不到 $MetadataPath，先跑 tools/package.ps1" }

$metas = Get-Content -Raw -Encoding UTF8 $MetadataPath | ConvertFrom-Json

$indexPath = Join-Path $Root 'index.json'
$revoked = @()
$existing = @{}
if (Test-Path $indexPath) {
    $old = Get-Content -Raw -Encoding UTF8 $indexPath | ConvertFrom-Json
    if ($old.revoked) { $revoked = @($old.revoked) }
    foreach ($p in $old.plugins) { $existing[$p.id] = $p }
}

$now = [DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ssZ')
$plugins = [System.Collections.Generic.List[object]]::new()

foreach ($meta in @($metas)) {
    $manifestPath = Join-Path $Root "plugins/$($meta.id)/manifest.json"
    if (-not (Test-Path $manifestPath)) { throw "找不到 $manifestPath" }
    $m = Get-Content -Raw -Encoding UTF8 $manifestPath | ConvertFrom-Json

    $releasedAt = $now
    $prev = $existing[$meta.id]
    if ($prev -and $prev.version -eq $meta.version -and $prev.sha256 -eq $meta.sha256 -and $prev.releasedAt) {
        $releasedAt = $prev.releasedAt
    }

    $plugins.Add([ordered]@{
        id             = $m.id
        name           = $m.name
        description    = $m.description
        author         = $m.author
        version        = $m.version
        license        = $m.license
        minHostVersion = $m.minHostVersion
        sdkVersion     = $m.sdkVersion
        didPrefix      = $m.didPrefix
        categories     = @($m.categories)
        confirmation   = [bool]$m.confirmation
        auth           = @($m.auth)
        permissions    = @($m.permissions)
        downloadUrl    = "https://github.com/$Repo/releases/download/$($meta.tag)/$($meta.fileName)"
        sha256         = $meta.sha256
        size           = [long]$meta.size
        tag            = $meta.tag
        releasedAt     = $releasedAt
        source         = 'official'
    })
}

$plugins = @($plugins | Sort-Object { $_.id })
$index = [ordered]@{
    schema      = 1
    generatedAt = $now
    revoked     = @($revoked)
    plugins     = $plugins
}
$json = ConvertTo-Json -InputObject $index -Depth 10
[IO.File]::WriteAllText($indexPath, $json + "`n", [Text.UTF8Encoding]::new($false))
Write-Host "index.json 已更新：$($plugins.Count) 个插件"