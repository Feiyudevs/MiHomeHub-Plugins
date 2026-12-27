#!/usr/bin/env pwsh
#requires -Version 7
<#
.SYNOPSIS
  校验 plugins/ 下所有插件清单与源码：JS 插件查脚本与禁用项，C# 插件额外编译工程。
.DESCRIPTION
  PR 与主分支 CI 的入口：manifest 字段 / 许可 / 权限白名单 / 危险 API 扫描 /（C#）dotnet build / assembly 存在性，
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

# 品牌归一键：合并前拦截「同一品牌被不同作者拆成两个目录 / 两个插件 id」。
# name：美的 / 美的智能 / 美的（官方） -> 美的；Midea / Midea Smart -> midea。
# id：midea / midea2 / midea-home / midea-ac -> midea。
function Get-BrandNameKey([string]$Name) {
    if ([string]::IsNullOrWhiteSpace($Name)) { return '' }
    $s = $Name.Normalize([Text.NormalizationForm]::FormKC).ToLowerInvariant()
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

function Get-BrandIdKey([string]$Id) {
    if ([string]::IsNullOrWhiteSpace($Id)) { return '' }
    $s = $Id.ToLowerInvariant()
    # 去掉尾部编号（midea2 / midea-2），再取连字符前的品牌骨架（midea-home / midea-ac -> midea）
    $s = [regex]::Replace($s, '[-_]?\d+$', '')
    $parts = $s -split '-'
    if ($parts.Count -gt 1) { $s = $parts[0] }
    $suffixes = @('home', 'smart', 'plugin', 'official', 'app', 'cloud', 'device', 'devices')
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

$SemVer = '^\d+\.\d+\.\d+$'
$IdPattern = '^[a-z][a-z0-9-]{1,23}$'
$PermissionPattern = '^(lan:(broadcast|udp:\d{1,5}|tcp:\d{1,5}|http(:\d{1,5})?|mdns)|cloud:[a-z0-9.-]+|storage)$'
$Categories = @(
    'ac', 'washer', 'dryer', 'oven', 'vacuum', 'mopping-machine', 'refrigerator',
    'lamp', 'water-heater', 'dishwasher', 'air-purifier', 'humidifier', 'dehumidifier',
    'feeder', 'curtain', 'sensor', 'switch', 'camera', 'other'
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

# JS 插件只能通过 host.* 访问宿主能力；进程、动态代码与浏览器网络 API 一律拒绝。
$BannedJsPatterns = @(
    '\brequire\s*\(',
    '\bprocess\s*\.',
    'child_process',
    '\beval\s*\(',
    '\bnew\s+Function\b',
    '\bimport\s*\(',
    '\bDeno\s*\.',
    '\bBun\s*\.',
    '\bfetch\s*\(',
    'XMLHttpRequest'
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
        'minHostVersion', 'didPrefix', 'entry', 'categories', 'confirmation', 'auth', 'permissions'
    )
    foreach ($key in $required) {
        if (-not (Has-Prop $m $key)) { Add-Err "$rel 缺少字段 $key" }
    }
    if (-not (Has-Prop $m 'id')) { return $null }

    $allowed = @($required) + @('runtime', 'sdkVersion', 'assembly', 'contributors', 'authActions', 'capabilities', 'visibility')
    foreach ($prop in $m.PSObject.Properties.Name) {
        if ($allowed -notcontains $prop) { Add-Err "$rel 含未定义字段 $prop" }
    }

    $runtimeRaw = if (Has-Prop $m 'runtime') { [string]$m.runtime } else { '' }
    if ($runtimeRaw -ne '' -and $runtimeRaw -notin @('js', 'csharp')) {
        Add-Err "$rel runtime 只能为 js 或 csharp：$runtimeRaw"
    }
    $isJs = $runtimeRaw -eq 'js' -or ($runtimeRaw -eq '' -and [string]::IsNullOrWhiteSpace([string]$m.assembly) -and ([string]$m.entry) -match '\.js$')
    $pluginDir = Split-Path -Parent $Path

    if ($m.schema -ne 1) { Add-Err "$rel schema 必须为 1" }
    if ($m.id -notmatch $IdPattern) { Add-Err "$rel id 不符合规则（小写字母数字与连字符，2~24 位）：$($m.id)" }
    if (-not $DirName.StartsWith('_') -and $m.id -ne $DirName) {
        Add-Err "$rel 目录名 $DirName 与 id $($m.id) 不一致"
    }
    if ($m.name -isnot [string] -or $m.name.Length -gt 32) { Add-Err "$rel name 必填且不超过 32 字" }
    if ($m.description -isnot [string] -or $m.description.Length -gt 120) { Add-Err "$rel description 必填且不超过 120 字" }
    if (Has-Prop $m 'visibility' -and $m.visibility -notin @('public', 'hidden')) {
        Add-Err "$rel visibility 只能为 public 或 hidden：$($m.visibility)"
    }
    if ($m.author -isnot [string] -or $m.author.Length -gt 64) { Add-Err "$rel author 必填且不超过 64 字" }
    if (Has-Prop $m 'contributors') {
        if ($m.contributors -isnot [array]) {
            Add-Err "$rel contributors 必须是数组（单人开发填 []）"
        } else {
            $seenContributors = @()
            foreach ($c in $m.contributors) {
                if ($c -isnot [string] -or [string]::IsNullOrWhiteSpace($c) -or $c.Length -gt 64) {
                    Add-Err "$rel contributors 的每一项必须是 1~64 字的名字"
                } elseif ($seenContributors -contains $c) {
                    Add-Err "$rel contributors 有重复名字：$c"
                } else {
                    $seenContributors += $c
                }
            }
        }
    }
    if ($m.version -notmatch $SemVer) { Add-Err "$rel version 必须是 x.y.z：$($m.version)" }
    if ($m.license -ne 'GPL-3.0-only') { Add-Err "$rel license 必须为 GPL-3.0-only" }
    if ($m.minHostVersion -notmatch $SemVer) { Add-Err "$rel minHostVersion 必须是 x.y.z：$($m.minHostVersion)" }
    if ($m.didPrefix -ne "$($m.id):") { Add-Err "$rel didPrefix 必须等于 id 加冒号（应为 $($m.id):）：$($m.didPrefix)" }

    if ($isJs) {
        $entry = [string]$m.entry
        if ([string]::IsNullOrWhiteSpace($entry) -or $entry -notmatch '\.js$') {
            Add-Err "$rel JS 插件的 entry 必须是 .js 脚本路径：$entry"
        } elseif ($entry -match '^[\\/]' -or $entry -match '(^|[\\/])\.\.([\\/]|$)') {
            Add-Err "$rel entry 不能是绝对路径或包含 ..：$entry"
        } elseif (-not (Test-Path (Join-Path $pluginDir ($entry -replace '\\', '/')))) {
            Add-Err "$rel 缺少入口脚本 $entry"
        }
        if (Has-Prop $m 'sdkVersion' -and $m.sdkVersion -and $m.sdkVersion -notmatch $SemVer) {
            Add-Err "$rel sdkVersion 必须是 x.y.z：$($m.sdkVersion)"
        }
    } else {
        if ($m.sdkVersion -notmatch $SemVer) { Add-Err "$rel sdkVersion 必须是 x.y.z：$($m.sdkVersion)" }
        if ($m.assembly -notmatch '\.dll$') { Add-Err "$rel assembly 必须是 .dll：$($m.assembly)" }
        if ([string]::IsNullOrWhiteSpace($m.entry)) { Add-Err "$rel entry 不能为空" }
    }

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

    if (Has-Prop $m 'authActions') {
        if ($m.authActions -isnot [array]) {
            Add-Err "$rel authActions 必须是数组（无辅助动作填 []）"
        } else {
            $actionKeys = @()
            foreach ($action in $m.authActions) {
                foreach ($k in @('key', 'label')) {
                    if (-not (Has-Prop $action $k)) { Add-Err "$rel authActions 项缺少 $k" }
                }
                if (-not (Has-Prop $action 'key')) { continue }
                if ($action.key -notmatch '^[a-zA-Z][a-zA-Z0-9_]{0,31}$') { Add-Err "$rel authActions.key 不合法：$($action.key)" }
                if ([string]::IsNullOrWhiteSpace($action.label)) { Add-Err "$rel authActions.label 不能为空" }
                if ($actionKeys -contains $action.key) { Add-Err "$rel authActions.key 重复：$($action.key)" }
                $actionKeys += $action.key
            }
        }
    }

    if (Has-Prop $m 'capabilities') {
        if ($m.capabilities -isnot [array]) {
            Add-Err "$rel capabilities 必须是数组（如 [\"service\"]，没有填 []）"
        } else {
            foreach ($cap in $m.capabilities) {
                if ($cap -isnot [string] -or $cap -notin @('service')) {
                    Add-Err "$rel capabilities 含未知能力：$cap（目前只支持 service）"
                }
            }
            if (($m.capabilities | Select-Object -Unique).Count -ne $m.capabilities.Count) {
                Add-Err "$rel capabilities 有重复项"
            }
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

    if (-not (Test-Path (Join-Path $pluginDir 'README.md'))) {
        Add-Err "$rel 同目录缺少 README.md"
    }

    if ($isJs) {
        # JS 插件：只扫脚本里的禁用 API，不需要编译
        $jsFiles = Get-ChildItem $pluginDir -Recurse -Filter *.js -File |
            Where-Object { $_.FullName -notmatch '[\\/](obj|bin|node_modules)[\\/]' }
        if (-not $jsFiles) {
            Add-Err "$rel 目录下没有 .js 脚本"
            return $m
        }
        foreach ($pattern in $BannedJsPatterns) {
            $hits = $jsFiles | Select-String -Pattern $pattern
            foreach ($hit in $hits) {
                Add-Err "$rel 禁止使用（$pattern）：$($hit.Path):$($hit.LineNumber)"
            }
        }
        return $m
    }

    # C# 插件（保留备用）：危险 API 扫描（只看插件自己的源码，跳过 bin/obj）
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
$seenBrandNames = @{}
$seenBrandIds = @{}
if (Test-Path $pluginsDir) {
    foreach ($dir in Get-ChildItem $pluginsDir -Directory | Sort-Object Name) {
        $manifestPath = Join-Path $dir.FullName 'manifest.json'
        if (-not (Test-Path $manifestPath)) {
            if ($dir.Name.StartsWith('_')) { continue }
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

            # 同一品牌只能有一个插件目录：品牌名或品牌 id 骨架撞车，都按重复品牌拦截，合并后才能进 main。
            $nameKey = Get-BrandNameKey ([string]$m.name)
            if ($nameKey) {
                if ($seenBrandNames.ContainsKey($nameKey)) {
                    $owner = $seenBrandNames[$nameKey]
                    Add-Err "同一品牌重复建了插件：plugins/$owner 与 plugins/$($dir.Name)（品牌名「$($m.name)」）。同一品牌只保留一个目录：请把 plugins/$($dir.Name) 的设备 / 代码并进 plugins/$owner，把 contributor 名字加入原目录 manifest.json 的 contributors，再把 version 加一，然后删除 plugins/$($dir.Name)"
                } else {
                    $seenBrandNames[$nameKey] = $dir.Name
                }
            }
            $idKey = Get-BrandIdKey ([string]$m.id)
            if ($idKey) {
                if ($seenBrandIds.ContainsKey($idKey)) {
                    $owner = $seenBrandIds[$idKey]
                    Add-Err "疑似同一品牌使用了多个 id：plugins/$owner 与 plugins/$($dir.Name)（$idKey）。同一品牌只保留一个目录 / 一个 id / 一个 didPrefix：请并入 plugins/$owner 并把名字加入 contributors，不要新建第二个同品牌插件"
                } else {
                    $seenBrandIds[$idKey] = $dir.Name
                }
            }
        }
    }
}

# ---------- plugins/README.md 目录中文对照表（只警告） ----------
$updateReadme = Join-Path $Root 'tools/update-plugins-readme.ps1'
if (Test-Path $updateReadme) {
    & pwsh -NoProfile -File $updateReadme -Root $Root -Check | Out-Null
    if ($LASTEXITCODE -ne 0) {
        Add-Warn 'plugins/README.md 与插件清单不一致：请运行 pwsh tools/update-plugins-readme.ps1 更新目录中文对照表'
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