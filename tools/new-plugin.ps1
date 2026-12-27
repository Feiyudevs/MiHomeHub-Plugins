#!/usr/bin/env pwsh
#requires -Version 7
<#
.SYNOPSIS
  按模板生成一个新品牌插件目录 plugins/<id>/（默认 JavaScript，主推）。
.DESCRIPTION
  供贡献者和 AI 助手快速起骨架：
  - js（默认）：复制 templates/brand-plugin-js，生成 manifest.json + index.js，改完脚本直接加载调试，无需编译。
  - csharp：复制 templates/brand-plugin，生成原生程序集工程（保留作后续 / 独立备用）。
  生成后仍需自己实现协议，并运行 tools/validate.ps1 校验。
.EXAMPLE
  pwsh tools/new-plugin.ps1 -Id hisense -Name "海信" -Author "your-github-name" -Category ac
.EXAMPLE
  pwsh tools/new-plugin.ps1 -Id hisense -Name "海信" -Author "your-github-name" -Runtime csharp
#>
[CmdletBinding()]
param(
  [Parameter(Mandatory)][string]$Id,
  [Parameter(Mandatory)][string]$Name,
  [Parameter(Mandatory)][string]$Author,
  [string]$Description = "",
  [string]$Category = "ac",
  [string]$Version = "0.1.0",
  [string]$MinHostVersion = "1.1.8",
  [ValidateSet("js", "csharp")][string]$Runtime = "js"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot

if ($Id -notmatch '^[a-z][a-z0-9-]{1,23}$') {
  throw "插件 id 必须以小写字母开头，只含小写字母、数字、连字符，长度 2~24：$Id"
}

function Get-BrandNameKey([string]$Text) {
  if ([string]::IsNullOrWhiteSpace($Text)) { return '' }
  $s = $Text.Normalize([Text.NormalizationForm]::FormKC).ToLowerInvariant()
  $s = [regex]::Replace($s, '[\s\p{P}\p{S}]', '')
  $suffixes = @(
    '智能家居平台', '智能家居插件', '智能家居版', '智能家居', '全屋智能', '家庭版', '官方版',
    '智能', '智家', '全屋', '家居', '家庭', '官方', '插件', '平台', '客户端', '家电', '空调',
    'home', 'smart', 'plugin', 'official', 'cloud', 'device'
  )
  $changed = $true
  while ($changed) {
    $changed = $false
    foreach ($suf in $suffixes) {
      if ($s.Length -gt $suf.Length -and $s.EndsWith($suf)) {
        $s = $s.Substring(0, $s.Length - $suf.Length)
        $changed = $true
        break
      }
    }
  }
  return $s
}

function Get-BrandIdKey([string]$Text) {
  if ([string]::IsNullOrWhiteSpace($Text)) { return '' }
  $s = $Text.ToLowerInvariant()
  $s = [regex]::Replace($s, '[-_]?\d+$', '')
  $parts = $s -split '-'
  if ($parts.Count -gt 1) { $s = $parts[0] }
  foreach ($suf in @('home', 'smart', 'plugin', 'official', 'app', 'cloud', 'device', 'devices')) {
    if ($s.Length -gt $suf.Length -and $s.EndsWith($suf)) { $s = $s.Substring(0, $s.Length - $suf.Length) }
  }
  return $s
}

$templateName = if ($Runtime -eq "js") { "brand-plugin-js" } else { "brand-plugin" }
$template = Join-Path $root "templates/$templateName"
$target = Join-Path $root "plugins/$Id"
if (-not (Test-Path $template)) { throw "找不到模板目录：$template" }
if (Test-Path $target) {
  throw "已存在同品牌插件目录：plugins/$Id。同一品牌只保留一个插件：请在原目录里继续扩充设备 / 代码，并把你的名字加到 manifest.json 的 contributors 数组，不要再建第二个同品牌插件。"
}

# 同品牌换了个名字 / 换了个 id 也拦住：引导去原目录扩充，而不是新建第二个插件。
$pluginsDir = Join-Path $root "plugins"
$newNameKey = Get-BrandNameKey $Name
$newIdKey = Get-BrandIdKey $Id
if (Test-Path $pluginsDir) {
  foreach ($dir in Get-ChildItem $pluginsDir -Directory | Where-Object { -not $_.Name.StartsWith('_') }) {
    $existingManifestPath = Join-Path $dir.FullName 'manifest.json'
    if (-not (Test-Path $existingManifestPath)) { continue }
    try { $existing = Get-Content -Raw -Encoding UTF8 $existingManifestPath | ConvertFrom-Json } catch { continue }
    $sameName = $newNameKey -and ((Get-BrandNameKey ([string]$existing.name)) -eq $newNameKey)
    $sameId = $newIdKey -and ((Get-BrandIdKey ([string]$existing.id)) -eq $newIdKey)
    if ($sameName -or $sameId) {
      throw "已存在同品牌插件：plugins/$($dir.Name)（$($existing.name)）。同一品牌只保留一个目录：请在 plugins/$($dir.Name) 里继续扩充设备 / 代码，把版本号加一、把自己的名字加入 manifest.json 的 contributors，不要新建 plugins/$Id。"
    }
  }
}

$allowedCategories = @(
  "ac", "washer", "dryer", "oven", "vacuum", "mopping-machine", "refrigerator",
  "lamp", "water-heater", "dishwasher", "air-purifier", "humidifier", "dehumidifier",
  "feeder", "curtain", "sensor", "switch", "camera", "other"
)
if ($allowedCategories -notcontains $Category) {
  throw "未知品类：$Category（可选：$($allowedCategories -join ', ')）"
}
if (-not $Description) { $Description = "$Name 设备接入" }

Copy-Item $template $target -Recurse

if ($Runtime -eq "js") {
  Get-ChildItem $target -Recurse -File | ForEach-Object {
    $text = [System.IO.File]::ReadAllText($_.FullName)
    $text = $text.Replace("mybrand", $Id)
    $text = $text.Replace("我的品牌", $Name)
    $text = $text.Replace("<author>", $Author)
    [System.IO.File]::WriteAllText($_.FullName, $text, [System.Text.UTF8Encoding]::new($false))
  }
  $manifestPath = Join-Path $target "manifest.json"
  $manifest = Get-Content $manifestPath -Raw -Encoding UTF8 | ConvertFrom-Json
  $manifest.id = $Id
  $manifest.name = $Name
  $manifest.description = $Description
  $manifest.author = $Author
  $manifest | Add-Member -NotePropertyName contributors -NotePropertyValue @($Author) -Force
  $manifest.version = $Version
  $manifest.minHostVersion = $MinHostVersion
  $manifest.runtime = "js"
  $manifest.didPrefix = "${Id}:"
  $manifest.entry = "index.js"
  $manifest.categories = @($Category)
  $manifest | ConvertTo-Json -Depth 10 | Set-Content $manifestPath -Encoding UTF8

  Write-Host ""
  Write-Host "已生成 JS 插件骨架：$target" -ForegroundColor Green
  Write-Host "  id       : $Id"
  Write-Host "  runtime  : js"
  Write-Host "  entry    : index.js"
  Write-Host "下一步："
  Write-Host "  1) 编辑 plugins/$Id/index.js 实现 discover / read / write（需要登录再加 authorize）"
  Write-Host "  2) 补全 manifest.json 的 permissions / auth / confirmation 与 README.md"
  Write-Host "  3) 用 MIHOMEHUB_PLUGIN_DEV_DIR 指向 plugins/$Id 本地调试，改完点「重新加载」即生效"
  Write-Host "  4) 运行 pwsh tools/update-plugins-readme.ps1 更新 plugins/README.md 中文品牌对照表"
  Write-Host "  5) 运行 pwsh tools/validate.ps1，全绿后提 PR；分享给别人用 pwsh tools/package.ps1 生成 .mhplugin"
  exit 0
}

# C# 原生插件（保留作后续 / 独立备用）
$pascal = ($Id -split '-' | ForEach-Object { $_.Substring(0, 1).ToUpperInvariant() + $_.Substring(1) }) -join ''
$namespace = "MiHomeHub.Plugin.$pascal"
$assembly = "MiHomeHub.Plugin.$pascal"
$entry = "$namespace.${pascal}Plugin"

Rename-Item (Join-Path $target "src/MiHomeHub.Plugin.MyBrand.csproj") "$assembly.csproj"
Rename-Item (Join-Path $target "src/MyBrandPlugin.cs") "${pascal}Plugin.cs"

Get-ChildItem $target -Recurse -File | ForEach-Object {
  $text = [System.IO.File]::ReadAllText($_.FullName)
  $text = $text.Replace("MiHomeHub.Plugin.MyBrand", $namespace)
  $text = $text.Replace("MyBrand", $pascal)
  $text = $text.Replace("mybrand", $Id)
  $text = $text.Replace("我的品牌", $Name)
  $text = $text.Replace("<author>", $Author)
  [System.IO.File]::WriteAllText($_.FullName, $text, [System.Text.UTF8Encoding]::new($false))
}

$manifestPath = Join-Path $target "manifest.json"
$manifest = Get-Content $manifestPath -Raw -Encoding UTF8 | ConvertFrom-Json
$manifest | Add-Member -NotePropertyName runtime -NotePropertyValue "csharp" -Force
$manifest.id = $Id
$manifest.name = $Name
$manifest.description = $Description
$manifest.author = $Author
$manifest | Add-Member -NotePropertyName contributors -NotePropertyValue @($Author) -Force
$manifest.version = $Version
$manifest.minHostVersion = $MinHostVersion
$manifest.didPrefix = "${Id}:"
$manifest.assembly = "$assembly.dll"
$manifest.entry = $entry
$manifest.categories = @($Category)
$manifest | ConvertTo-Json -Depth 10 | Set-Content $manifestPath -Encoding UTF8

Write-Host ""
Write-Host "已生成原生插件骨架：$target" -ForegroundColor Green
Write-Host "  id       : $Id"
Write-Host "  entry    : $entry"
Write-Host "  assembly : $assembly.dll"
Write-Host "下一步："
Write-Host "  1) 编辑 plugins/$Id/src/${pascal}Plugin.cs 实现 Discover / Read / Write（需要登录再实现 IPluginAuthFlow）"
Write-Host "  2) 补全 manifest.json 的 permissions / auth / confirmation 与 README.md"
Write-Host "  3) 运行 pwsh tools/update-plugins-readme.ps1 更新 plugins/README.md 中文品牌对照表"
Write-Host "  4) 运行 pwsh tools/validate.ps1，全绿后提 PR"