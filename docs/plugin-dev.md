# 插件开发指南（C# 原生，备用）

> **新插件请优先用 JavaScript**：见 [plugin-dev-js.md](plugin-dev-js.md)。本文档对应 `runtime: "csharp"` 的原生 .NET 插件，当前保留作后续 / 独立备用，不作为社区主推方式。
>
> 真实品牌的完整 C# 示例见 [`plugins/midea/`](../plugins/midea/)：美的（局域网发现、美居 V2/V3 授权、空调 / 洗烘 / 冰箱 / 热水器 / 净饮等协议），可作为复杂原生插件的参考；石头（邮箱验证码登录、扫地机 / 洗地机面板）见 [`plugins/roborock/`](../plugins/roborock/)；涂鸦（OpenAPI 签名、功能点表生成控件、喂食计划与记录）见 [`plugins/tuya/`](../plugins/tuya/)；海尔（账号登录与令牌刷新、WebSocket 网关、数字模型）见 [`plugins/haier/`](../plugins/haier/)。

## 1. 插件是什么

一个 C# 品牌插件是一个 .NET 10 类库，实现 SDK 里的 `IBrandPlugin`，包含：

- `manifest.json`：品牌 id、did 前缀、程序集/入口类型、声明式登录表单、权限声明（`runtime: "csharp"` 或省略 runtime 且带 `assembly`）；可选 `contributors` 数组记录共同贡献者。
- 一个品牌只对应一个插件目录 / 一个 `didPrefix`；多人扩充同一品牌时在原目录修改并把名字加进 `contributors`，不要另建第二个同品牌插件。
- 编译出的 dll：宿主按 manifest 的 `entry` 加载，SDK 由宿主提供（不随插件分发）。

宿主把第三方设备投影成「伪米家设备」：did = `<didPrefix><设备 Id>`，列表、卡片、场景、AI 面板沿用现有界面，插件不需要关心 UI。

## 2. 最小实现

```csharp
public sealed class MyBrandPlugin : IBrandPlugin
{
    public IThirdPartyProvider CreateProvider(IPluginHost host) => new MyBrandProvider(host);
}

public sealed class MyBrandProvider : IThirdPartyProvider
{
    public string DidPrefix => "mybrand:";                       // 与 manifest.didPrefix 一致
    public IReadOnlyList<ThirdPartyDevice> Devices { get; }      // 当前已知设备
    public Task<int> DiscoverAsync(CancellationToken ct);         // 扫局域网 / 拉云端，返回发现数量
    public Task<DeviceSnapshot?> ReadAsync(string deviceId, CancellationToken ct);   // 传 Id（不带前缀）
    public Task WriteAsync(string deviceId, ThirdPartyCommand command, CancellationToken ct);
}
```

要点：

- `ThirdPartyDevice.Brand` 填 manifest 的 `id`；`Id` 是品牌内唯一标识（MAC / 云端设备 id，不含前缀）。
- `ReadAsync` 不认识的字段一律留 `null`，不要猜；原始字段放进 `DeviceSnapshot.Raw`，客户端排障区会原样显示。
- `WriteAsync` 不支持的能力抛 `NotSupportedException`，协议失败抛其他异常——**不要静默成功**。
- `Category` 决定投影成的卡片类型：`ac` / `washer` / `dryer` / `oven` / `vacuum` / `refrigerator` 等。

## 3. 凭据与登录

需要账号 / 令牌的品牌：

1. 在 `manifest.json` 的 `auth` 里声明表单字段：

   ```json
   "auth": [
     { "key": "account", "type": "text", "label": "账号", "required": true },
     { "key": "password", "type": "password", "label": "密码", "required": true },
     { "key": "region", "type": "select", "label": "区域",
       "options": [ { "value": "cn", "label": "中国" }, { "value": "eu", "label": "欧洲" } ] }
   ]
   ```

   支持类型：`text` / `password` / `token` / `select` / `qr`。宿主用通用 UI 渲染，不需要改客户端。

2. 客户端 provider 类（`CreateProvider` 返回的对象）同时实现 `IPluginAuthFlow`：

   ```csharp
   public Task<PluginAuthResult> AuthorizeAsync(IReadOnlyDictionary<string, string> fields, CancellationToken ct)
   ```

   登录成功后用 `host.SaveCredential("refresh_token", token)` 保存；平时用 `host.GetCredential("refresh_token")` 读取。

3. 凭据由宿主加密落盘，键名自己约定；不要把凭据写进 `DataDirectory` 或日志。

4. 零基础接口资料采集、App / 小程序取令牌、水电燃气授权链接等完整流程见 [ai-plugin-guide.md](ai-plugin-guide.md)。当前客户端表单只支持 `text` / `password` / `token` / `select`；`qr` 仅保留类型，扫码 / 授权类登录请改成「粘贴回调链接或授权码」字段。

## 4. 权限声明

`manifest.json` 的 `permissions` 会在安装时展示给用户，只允许以下格式：

| 写法 | 含义 |
| --- | --- |
| `lan:broadcast` | 局域网广播发现 |
| `lan:udp:7000` / `lan:tcp:8080` | 指定端口的局域网通信 |
| `lan:mdns` | mDNS 发现 |
| `cloud:api.example.com` | 访问指定云端域名 |
| `storage` | 使用插件专属数据目录 |

按实际需要最小化声明；声明外的网络行为在审核时会被拒绝。

## 5. 局域网发现与确认接入

`manifest.json` 的 `confirmation: true` 表示这是零配置局域网发现的品牌：扫到的设备可能是邻居家的，必须用户在客户端确认「添加」（或云端账号档案 `CloudOwned = true` 自动认领）后才会投影成卡片。纯云端 / 需要绑定账号的品牌填 `false`。

## 6. 调试与本地验证

```powershell
# 校验所有插件（C# 插件会跑 dotnet build）
pwsh tools/validate.ps1

# 只查清单与源码，不编译
pwsh tools/validate.ps1 -SkipBuild

# 打包（生成 artifacts/packages/*.mhplugin 与 metadata.json）
pwsh tools/package.ps1

# 演练发布与索引更新（不实际调 gh）
pwsh tools/publish-release.ps1 -DryRun
pwsh tools/update-index.ps1 -Repo Feiyudevs/MiHomeHub-Plugins
```

客户端加载路径：`%APPDATA%\Feiyu\MiHomeHub\plugins\<id>\<version>\`，manifest 与 dll 同目录。用户在 MiHomeHub「设置 → 第三方 → 接入设置 → 插件」页看到的是本仓库 `index.json` 里的插件，点「安装」后下载、校验摘要并解压到这个目录，启动或安装完成即自动加载。

本地联调（还没合并上架前）：

- **直接加载本地目录（推荐，改完代码重新编译即可调试）**：设置环境变量 `MIHOMEHUB_PLUGIN_DEV_DIR`，可指向单个插件目录（含 `manifest.json`）或上级目录（如本仓库的 `plugins/`），多个路径用 `;` 分隔。宿主会从目录里找最新编译出的 dll（`bin/Debug|Release/net10.0` 或 `src/bin/Debug|Release/net10.0`），直接当作已装插件加载，不需要打包、不需要索引、也不受市场下架状态影响；客户端「接入设置 → 插件」页会把它们列在最前（标「本地调试」），改完代码点「重新加载」即可换新 dll。

```powershell
$env:MIHOMEHUB_PLUGIN_DEV_DIR = "I:\AICode\MiHomeHub\MiHomeHub-Plugins\plugins"
```

- **走完整市场链路（打包 / 校验 SHA256 / 安装 / 更新 / 卸载）**：

```powershell
# 用 tools/package.ps1 打出 .mhplugin，把 index.json 放到本地任意静态 HTTP 服务上
$env:MIHOMEHUB_PLUGIN_INDEX = "http://127.0.0.1:8000/index.json"
# 打开「接入设置 → 插件 → 刷新清单」即可走一遍安装 / 登录 / 更新 / 卸载
```

两个环境变量都不设时客户端只读 GitHub 上的正式清单、只加载已安装插件。

## 7. 禁止使用的 API

`tools/validate.ps1` 会扫描并拒绝以下内容（出现即校验失败）：

- 进程：`System.Diagnostics.Process`、`Process.Start`
- 注册表 / Win32：`Microsoft.Win32`、`Registry`、`DllImport`、`LibraryImport`
- 动态加载：`Assembly.Load*`、`AssemblyLoadContext`、`AppDomain.*`
- 其他：`Environment.FailFast`、`Marshal.GetDelegateForFunctionPointer`、`System.IO.Pipes`、`HttpListener`、`Environment.GetFolderPath`、`SpecialFolder`

需要落盘只写 `IPluginHost.DataDirectory`；需要 HTTP 直接用 `HttpClient`，但域名必须在 `permissions` 里声明。

## 8. 插件文件（.mhplugin）与分享

- `tools/package.ps1` 产出的 `<id>-<version>.mhplugin` 就是 zip 结构的插件包（根目录 `manifest.json` + 入口文件 + `README.md` + `LICENSE`），与 GitHub Release 上发布的文件完全一样。
- 分享给别人：对方在 MiHomeHub「接入设置 → 插件 → 从文件安装」选中即可；已安装插件也可以在插件行点「导出」重新生成一份 `.mhplugin`。
- 想上架给所有用户用：把插件提交到本仓库，合并后 CI 自动发布 Release 并更新 `index.json`。
- 感谢每一位为社区添砖加瓦的朋友，欢迎分享你的作品。

## 9. SDK 版本

`manifest.sdkVersion` 只对 C# 插件必填，必须与 `sdk/MiHomeHub.Plugin.Sdk/MiHomeHub.Plugin.Sdk.csproj` 的 `Version` 一致（当前 `1.0.0`）。SDK 只在主版本内保持二进制兼容；破坏性修改会同时提升主版本并更新本文档。JS 插件不依赖 SDK 程序集，不需要填写 `sdkVersion`。

## 10. 通用扩展契约（可选）

宿主不按品牌写分支：插件只要实现下面的通用接口并返回声明式数据，宿主就自动渲染 / 接管。设备详情页、空调卡片、洗地机面板、登录表单都复用同一套宿主界面。

### 自定义面板：`IPluginPanelSource` + `IPluginPropControl`

设备是标准品类面板表达不了的特殊形态（厨电、净水器、专有档位设备等）时实现这两个接口：

- `GetPanel(deviceId)` 返回 `PluginPanelDefinition`：`Title` + `Items` 控件列表。控件 `Type` 支持 `bool` / `enum` / `number` / `text`；`enum` 带 `Options`，`number` 用 `Min` / `Max` / `Step` / `Stepper` / `Unit`，`Writable` 为 `true` 才可写（`text` 始终只读）。`GetPanel` 里不要发网络请求。
- 当前值放在 `DeviceSnapshot.Props`，键就是控件的 `Key`（`bool` 用 1/0，`enum` / `number` 用数值，`text` 用字符串）。
- 用户改动控件时宿主调用 `SetPropAsync(deviceId, key, value, ct)`，插件把它翻成品牌协议再刷新状态。

### 空调模式表：`IPluginAcSchemaSource`

空调设备返回 `AcControlSchema`：模式 / 风速的 `Value` + `Label` 列表、温度范围与步长、模式 / 温度 / 风速对应的 `siid` / `piid`；风速只有升 / 降动作时把 `HasFanActions` 设为 `true` 并给出动作的 `siid` / `aiid`。宿主投影设备时统一按这张表渲染空调卡片，不再按品牌判断。

### 洗地机状态：`DeviceSnapshot.FloorWasher`

洗地机类设备把状态填进 `FloorWasherState`：`CleanMode` / `Suction` / `WaterLevel` / `BrushSpeed` / `CleanserAmount` / `AssistPower`、自清洁与烘干开关、`Dps` 原始位图等，宿主洗地机控制面板直接读取这些通用字段。

### 热水器首屏面板：`IPluginWaterHeaterSchemaSource`

`Category = "water-heater"` 的设备实现该接口，返回 `PluginWaterHeaterSchema`（目标水温 `TempMin` / `TempMax` / `TempStep` 与 `Modes` 模式表）。状态用 `DeviceSnapshot.TargetTemp` / `Mode`，写入走 `TargetTemp` / `Mode` 命令，宿主自动套现有热水器首屏温控面板。

### 窗帘首屏面板：`IPluginCurtainSchemaSource`

`Category = "curtain"` 的设备实现该接口，返回 `PluginCurtainSchema`（`HasPosition` / `HasTarget` / `TargetMin` / `TargetMax`）。状态用 `DeviceSnapshot.CurtainPosition`（0–100），写入接收 `CurtainMotor`（1 打开 / 2 关闭 / 0 暂停）与 `CurtainTarget`（目标开合度）命令，宿主自动套打开 / 暂停 / 关闭与开合度滑杆。

### 其它已内置的通用特殊面板

- 空调：`IPluginAcSchemaSource`（见上）。
- 扫地机：`Category = "vacuum"` + `DeviceSnapshot.Vacuum`，宿主自动出电量 / 吸力 / 水量 / 拖布 / 勿扰 / 耗材面板；控制走 `Start` / `Pause` / `Charge` / `FindMe` / `VacuumFan` / `VacuumWater` / `VacuumMop` / `VacuumDnd`。
- 洗衣机 / 干衣机 / 蒸烤箱：`Category = "washer"` / `"dryer"` / `"oven"` + `Running` / `Status` / `RemainingMinutes`（参数放 `Raw` 的 `program` / `waterTemp` / `intensity` / `spin` / `dryness` / `waterLevel`），宿主自动出运行状态与参数面板。

**其余设备一律走通用面板**：实现 `IPluginPanelSource` + `IPluginPropControl` 返回控件列表即可，不需要再为每个品牌加宿主分支。

### 登录辅助动作：`IPluginAuthActionFlow`

登录需要「先发验证码、再填码登录」这类多步操作时：

1. `manifest.json` 增加 `authActions`，例如 `[{ "key": "send_code", "label": "发送验证码" }]`；
2. 插件实现 `RunAuthActionAsync(action, fields, ct)`，收到用户当前填写的字段（键与 `auth[].key` 一致），执行发码 / 预登录等动作并把结果文本放进 `PluginAuthResult.Detail`；
3. 宿主在登录表单下按 `authActions` 渲染按钮，点按钮调用对应动作；「登录并同步」仍走 `IPluginAuthFlow.AuthorizeAsync`。