#!/usr/bin/env pwsh
#requires -Version 7
<#
.SYNOPSIS
  生成 plugins/README.md：插件目录（英文 id）与中文品牌名 / 支持品类的对照表。
.DESCRIPTION
  扫描 plugins/ 下所有非 _ 开头的插件目录，读取 manifest.json 生成对照表；
  新增或修改插件后重新运行即可。
  -Check 只检查文件是否最新、不写文件（过期时以退出码 1 结束，供 validate.ps1 提醒）。
#>
[CmdletBinding()]
param(
    [string]$Root = (Split-Path -Parent $PSScriptRoot),
    [switch]$Check
)

$ErrorActionPreference = 'Stop'

$categoryLabels = [ordered]@{
    'ac'              = '空调'
    'washer'          = '洗衣机'
    'dryer'           = '干衣机'
    'oven'            = '蒸烤箱'
    'vacuum'          = '扫地机'
    'mopping-machine' = '洗地机'
    'refrigerator'    = '冰箱'
    'lamp'            = '灯'
    'water-heater'    = '热水器'
    'dishwasher'      = '洗碗机'
    'air-purifier'    = '净化器'
    'humidifier'      = '加湿器'
    'dehumidifier'    = '除湿机'
    'feeder'          = '喂食器'
    'camera'          = '摄像头'
    'curtain'         = '窗帘'
    'sensor'          = '传感器'
    'switch'          = '开关'
    'other'           = '其他'
}

$pluginsDir = Join-Path $Root 'plugins'
$rows = [System.Collections.Generic.List[string]]::new()

foreach ($dir in Get-ChildItem $pluginsDir -Directory | Where-Object { -not $_.Name.StartsWith('_') } | Sort-Object Name) {
    $manifestPath = Join-Path $dir.FullName 'manifest.json'
    if (-not (Test-Path $manifestPath)) { continue }
    $m = Get-Content -Raw -Encoding UTF8 $manifestPath | ConvertFrom-Json

    $caps = @()
    if ($m.PSObject.Properties.Name -contains 'capabilities' -and $m.capabilities) {
        $caps = @($m.capabilities)
    }

    $labels = @()
    foreach ($c in @($m.categories)) {
        if ([string]::IsNullOrWhiteSpace([string]$c)) { continue }
        $labels += if ($categoryLabels.Contains([string]$c)) { $categoryLabels[[string]$c] } else { [string]$c }
    }
    $categoryText = if ($caps -contains 'service') { '生活服务' } elseif ($labels.Count -gt 0) { $labels -join '、' } else { '其他' }

    $authors = @(@($m.author) + @($m.contributors) | Where-Object { -not [string]::IsNullOrWhiteSpace([string]$_) } | Select-Object -Unique)
    $desc = ([string]$m.description).Replace('|', '\|').Replace("`r", '').Replace("`n", ' ').Trim()

    $rows.Add(('| [`{0}`]({0}/) | {1} | {2} | {3} | {4} |' -f $dir.Name, $m.name, $categoryText, $desc, ($authors -join '、')))
}

$lines = [System.Collections.Generic.List[string]]::new()
$lines.Add('# 插件目录一览（英文目录名 → 中文品牌）')
$lines.Add('')
$lines.Add('> 本文件由 `pwsh tools/update-plugins-readme.ps1` 根据各插件的 `manifest.json` 自动生成，新增或修改插件后请重新运行，**不要手改**。')
$lines.Add('>')
$lines.Add('> `plugins/` 下的目录名固定为插件的英文 id（同时是设备的 `didPrefix`，例如 `midea:`），在 MiHomeHub 里显示的是「品牌名」列的中文名。')
$lines.Add('')
$lines.Add('| 目录 | 品牌名 | 支持品类 | 说明 | 作者 |')
$lines.Add('| --- | --- | --- | --- | --- |')
foreach ($row in $rows) { $lines.Add($row) }
$lines.Add('')
$lines.Add('> `_example*/` 为开发示例（不打包上架），`_shared/` 为共享源码目录，均不在上表内。')
$lines.Add('')

$content = ($lines -join "`n")
$target = Join-Path $pluginsDir 'README.md'
$utf8 = [Text.UTF8Encoding]::new($false)

if ($Check) {
    $existing = if (Test-Path $target) { [IO.File]::ReadAllText($target) } else { '' }
    if ($existing.Replace("`r`n", "`n") -ne $content) { exit 1 }
    exit 0
}

[IO.File]::WriteAllText($target, $content, $utf8)
Write-Host "plugins/README.md 已更新：$($rows.Count) 个插件"
