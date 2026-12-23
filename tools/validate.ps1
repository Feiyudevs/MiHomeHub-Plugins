#!/usr/bin/env pwsh
#requires -Version 7
<#
.SYNOPSIS
  校验 plugins/ 下所有插件清单与源码，并编译每个插件工程。
.DESCRIPTION
  PR 与主分支 CI 的入口：manifest 字段 / 许可 / 权限白名单 / 危险 API 扫描 / dotnet build / assembly 存在性，
  并检查 index.json 结构。有任何错误时以非零退出码结束。
#>
[CmdletBinding()]
param(
    [string]$Root = (Split-Path -Parent $PSScriptRoot),
    [switch]$SkipBuild
)

$ErrorActionPreference = 'Stop'
$script:Errors = [System.Collections.Generic.List[string]]::new()

function Add-Err([string]$Message) {
    $script:Errors.Add($Message)
    Write-Host "  ERROR  $Message" -ForegroundColor Red
}

function Add-Warn([string]$Message) {
    Write-Host "  WARN   $Message" -ForegroundColor Yellow
}

function Has-Prop($Obj, [string]$Name) {
    return $null -ne $Obj -and ($Obj.PSObject.Properties.Name -contains $Name)
}

$SemVer = '^\d+\.\d+\.\d+$'
$IdPattern = '^[a-z][a-z0-9-]{1,23}$'
$PermissionPattern = '^(lan:(broadcast|udp:\d{1,5}|tcp:\d{1,5}|mdns)|cloud:[a-z0-9.-]+|storage)$'
$Categories = @(
    'ac', 'washer', 'dryer', 'oven', 'vacuum', 'mopping-machine', 'refrigerator',
    'lamp', 'water-heater', 'dishwasher', 'air-purifier', 'humidifier', 'dehumidifier',
    'feeder', 'curtain', 'sensor', 'switch', 'other'
)
$AuthTypes = @('text', 'password', 'token', 'select', 'qr')

# 禁止在插件源码里出现的危险 API（正则）。
# 插件只能通过 IPluginHost 读写凭据、写 DataDirectory；不走 SDK 的进程 / 注册表 / 动态加载 / P/Invoke 一律拒绝。
$BannedPatterns = @(
    'System\.Diagnostics\.Process',
    '\bProcess\.Start\b',
    'Microsoft\.Win32',
    '\bDllImport\b',
    '\bLibraryImport\b',
    'Assembly\.Load',
    'AssemblyLoadContext',
    '\bAppDomain\.',
    'Environment\.FailFast',
    'Marshal\.GetDelegateForFunctionPointer',
    'System\.IO\.Pipes',
    '\bHttpListener\b',
    'Environment\.GetFolderPath',
    'SpecialFolder',
    '\bRegistry\b'
)

function Test-Manifest($Path, [string]$DirName) {
    $rel = [IO.Path]::GetRelativePath($Root, $Path)
    Write-Host "== $rel"
    try {
        $m = Get-Content -Raw -Encoding UTF8 $Path | ConvertFrom-Json
    } catch {
        Add-Err "$rel 不是合法 JSON：$($_.Exception.Message)"
        return $null
    }

    $required = @(
        'schema', 'id', 'name', 'description', 'author', 'version', 'license',
        'minHostVersion', 'sdkVersion', 'didPrefix', 'assembly', 'entry',
        'categories', 'confirmation', 'auth', 'permissions'
    )
    foreach ($key in $required) {
        if (-not (Has-Prop $m $key)) { Add-Err "$rel 缺少字段 $key" }
    }
    if (-not (Has-Prop $m 'id')) { return $null }

    $allowed = $required
    foreach ($prop in $m.PSObject.Properties.Name) {
        if ($allowed -notcontains $prop) { Add-Err "$rel 含未定义字段 $prop" }
    }

    if ($m.schema -ne 1) { Add-Err "$rel schema 必须为 1" }
    if ($m.id -notmatch $IdPattern) { Add-Err "$rel id 不符合规则（小写字母数字与连字符，2~24 位）：$($m.id)" }
    if (-not $DirName.StartsWith('_') -and $m.id -ne $DirName) {
        Add-Err "$rel 目录名 $DirName 与 id $($m.id) 不一致"
    }
    if ($m.name -isnot [string] -or $m.name.Length -gt 32) { Add-Err "$rel name 必填且不超过 32 字" }
    if ($m.description -isnot [string] -or $m.description.Length -gt 120) { Add-Err "$rel description 必填且不超过 120 字" }
    if ($m.author -isnot [string] -or $m.author.Length -gt 64) { Add-Err "$rel author 必填且不超过 64 字" }
    if ($m.version -notmatch $SemVer) { Add-Err "$rel version 必须是 x.y.z：$($m.version)" }
    if ($m.license -ne 'GPL-3.0-only') { Add-Err "$rel license 必须为 GPL-3.0-only" }
    if ($m.minHostVersion -notmatch $SemVer) { Add-Err "$rel minHostVersion 必须是 x.y.z：$($m.minHostVersion)" }
    if ($m.sdkVersion -notmatch $SemVer) { Add-Err "$rel sdkVersion 必须是 x.y.z：$($m.sdkVersion)" }
    if ($m.didPrefix -ne "$($m.id):") { Add-Err "$rel didPrefix 必须等于 id 加冒号（应为 $($m.id):）：$($m.didPrefix)" }
    if ($m.assembly -notmatch '\.dll$') { Add-Err "$rel assembly 必须是 .dll：$($m.assembly)" }
    if ([string]::IsNullOrWhiteSpace($m.entry)) { Add-Err "$rel entry 不能为空" }

    if ($m.categories -isnot [array] -or $m.categories.Count -eq 0) {
        Add-Err "$rel categories 至少一项"
    } else {
        foreach ($c in $m.categories) {
            if ($Categories -notcontains $c) { Add-Err "$rel categories 含未知品类 $c" }
        }
        if (($m.categories | Select-Object -Unique).Count -ne $m.categories.Count) {
            Add-Err "$rel categories 有重复项"
        }
    }

    if ($m.confirmation -isnot [bool]) { Add-Err "$rel confirmation 必须是布尔值" }

    if ($m.auth -isnot [array]) {
        Add-Err "$rel auth 必须是数组（无登录填 []）"
    } else {
        $keys = @()
        foreach ($field in $m.auth) {
            foreach ($k in @('key', 'type', 'label')) {
                if (-not (Has-Prop $field $k)) { Add-Err "$rel auth 字段缺少 $k" }
            }
            if (-not (Has-Prop $field 'key')) { continue }
            if ($field.key -notmatch '^[a-zA-Z][a-zA-Z0-9_]{0,31}$') { Add-Err "$rel auth.key 不合法：$($field.key)" }
            if ($AuthTypes -notcontains $field.type) { Add-Err "$rel auth.type 不支持：$($field.type)" }
            if ([string]::IsNullOrWhiteSpace($field.label)) { Add-Err "$rel auth.label 不能为空" }
            if ($field.type -eq 'select' -and (-not (Has-Prop $field 'options') -or $field.options.Count -eq 0)) {
                Add-Err "$rel auth 字段 $($field.key) 是 select 但没有 options"
            }
            if ($keys -contains $field.key) { Add-Err "$rel auth.key 重复：$($field.key)" }
            $keys += $field.key
        }
    }

    if ($m.permissions -isnot [array]) {
        Add-Err "$rel permissions 必须是数组（无网络与存储填 []）"
    } else {
        foreach ($p in $m.permissions) {
            if ($p -notmatch $PermissionPattern) { Add-Err "$rel permissions 含不允许的项：$p" }
        }
        if (($m.permissions | Select-Object -Unique).Count -ne $m.permissions.Count) {
            Add-Err "$rel permissions 有重复项"
        }
    }

    $pluginDir = Split-Path -Parent $Path
    if (-not (Test-Path (Join-Path $pluginDir 'README.md'))) {
        Add-Err "$rel 同目录缺少 README.md"
    }

    # 危险 API 扫描（只看插件自己的源码，跳过 bin/obj）
    $csFiles = Get-ChildItem $pluginDir -Recurse -Filter *.cs -File |
        Where-Object { $_.FullName -notmatch '[\\/](obj|bin)[\\/]' }
    if (-not $csFiles) {
        Add-Err "$rel 目录下没有 .cs 源码"
    }
    foreach ($pattern in $BannedPatterns) {
        $hits = $csFiles | Select-String -Pattern $pattern
        foreach ($hit in $hits) {
            Add-Err "$rel 禁止使用危险 API（$pattern）：$($hit.Path):$($hit.LineNumber)"
        }
    }

    # 编译验证
    $csproj = Get-ChildItem $pluginDir -Recurse -Filter *.csproj -File |
        Where-Object { $_.FullName -notmatch '[\\/](obj|bin)[\\/]' } |
        Select-Object -First 1
    if (-not $csproj) {
        Add-Err "$rel 没有找到 .csproj 工程"
        return $m
    }
    if ($SkipBuild) { return $m }

    Write-Host "   build  $([IO.Path]::GetRelativePath($Root, $csproj.FullName))"
    $buildOut = & dotnet build $csproj.FullName -c Release --nologo -v q 2>&1
    if ($LASTEXITCODE -ne 0) {
        Add-Err "$rel 编译失败："
        $buildOut | ForEach-Object { Write-Host "    $_" -ForegroundColor DarkGray }
        return $m
    }
    $built = Get-ChildItem $pluginDir -Recurse -Filter $m.assembly -File |
        Where-Object { $_.FullName -match '[\\/]bin[\\/]Release[\\/]' } |
        Select-Object -First 1
    if (-not $built) {
        Add-Err "$rel 编译产物里找不到 assembly：$($m.assembly)"
    }
    return $m
}

Write-Host "校验插件（根目录：$Root）"

# ---------- 插件清单 ----------
$pluginsDir = Join-Path $Root 'plugins'
$manifests = @()
$seenIds = @{}
$seenPrefixes = @{}
if (Test-Path $pluginsDir) {
    foreach ($dir in Get-ChildItem $pluginsDir -Directory | Sort-Object Name) {
        $manifestPath = Join-Path $dir.FullName 'manifest.json'
        if (-not (Test-Path $manifestPath)) {
            Add-Err "plugins/$($dir.Name) 缺少 manifest.json"
            continue
        }
        $m = Test-Manifest $manifestPath $dir.Name
        if (-not $m) { continue }
        $manifests += $m
        if (-not $dir.Name.StartsWith('_')) {
            if ($seenIds.ContainsKey($m.id)) { Add-Err "插件 id 重复：$($m.id)（$($seenIds[$m.id]) 与 $($dir.Name)）" }
            else { $seenIds[$m.id] = $dir.Name }
            if ($seenPrefixes.ContainsKey($m.didPrefix)) { Add-Err "didPrefix 重复：$($m.didPrefix)（$($m.id) 与 $($seenPrefixes[$m.didPrefix])）" }
            else { $seenPrefixes[$m.didPrefix] = $m.id }
        }
    }
}

# ---------- index.json ----------
$indexPath = Join-Path $Root 'index.json'
if (Test-Path $indexPath) {
    Write-Host "== index.json"
    try {
        $index = Get-Content -Raw -Encoding UTF8 $indexPath | ConvertFrom-Json
    } catch {
        Add-Err "index.json 不是合法 JSON：$($_.Exception.Message)"
        $index = $null
    }
    if ($index) {
        if ($index.schema -ne 1) { Add-Err "index.json schema 必须为 1" }
        if ($index.revoked -isnot [array]) { Add-Err "index.json revoked 必须是数组" }
        if ($index.plugins -isnot [array]) {
            Add-Err "index.json plugins 必须是数组"
        } else {
            $indexIds = @()
            foreach ($p in $index.plugins) {
                if ([string]::IsNullOrWhiteSpace($p.id)) { Add-Err "index.json 有条目缺少 id"; continue }
                if ($indexIds -contains $p.id) { Add-Err "index.json 插件重复：$($p.id)" }
                $indexIds += $p.id
                if ($p.sha256 -notmatch '^[a-f0-9]{64}$') { Add-Err "index.json $($p.id) sha256 不合法" }
                if ($p.downloadUrl -notmatch '^https://') { Add-Err "index.json $($p.id) downloadUrl 不合法" }
                if ($p.size -isnot [int] -and $p.size -isnot [long]) { Add-Err "index.json $($p.id) size 不合法" }
            }
        }
    }
}

Write-Host ""
if ($script:Errors.Count -gt 0) {
    Write-Host "校验失败：$($script:Errors.Count) 个错误" -ForegroundColor Red
    exit 1
}
Write-Host "校验通过：$($manifests.Count) 个插件" -ForegroundColor Green
exit 0