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

    $runtimeRaw = if ($m.PSObject.Properties.Name -contains 'runtime') { [string]$m.runtime } else { '' }
    $isJs = ($runtimeRaw -eq 'js') -or ($runtimeRaw -eq '' -and [string]::IsNullOrWhiteSpace([string]$m.assembly) -and ([string]$m.entry) -match '\.js$')
    $contributors = @()
    if ($m.PSObject.Properties.Name -contains 'contributors' -and $m.contributors) {
        $contributors = @($m.contributors | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
    }
    # 先落到变量里再写进清单：if 表达式直接放在哈希表里时，单项 / 空数组会被 PowerShell 拆成标量或 null
    $capabilities = @()
    if ($m.PSObject.Properties.Name -contains 'capabilities' -and $m.capabilities) {
        $capabilities = @($m.capabilities)
    }
    $authActions = @()
    if ($m.PSObject.Properties.Name -contains 'authActions' -and $m.authActions) {
        $authActions = @($m.authActions)
    }

    $plugins.Add([ordered]@{
        id             = $m.id
        name           = $m.name
        visibility     = if ($m.PSObject.Properties.Name -contains 'visibility' -and $m.visibility -eq 'hidden') { 'hidden' } else { 'public' }
        description    = $m.description
        author         = $m.author
        contributors   = $contributors
        version        = $m.version
        license        = $m.license
        minHostVersion = $m.minHostVersion
        runtime        = if ($isJs) { 'js' } else { 'csharp' }
        sdkVersion     = "$($m.sdkVersion)"
        didPrefix      = $m.didPrefix
        categories     = @($m.categories)
        capabilities   = $capabilities
        confirmation   = [bool]$m.confirmation
        auth           = @($m.auth)
        authActions    = $authActions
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